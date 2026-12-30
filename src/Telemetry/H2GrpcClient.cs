using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Apsil.Agent.Common;

namespace Apsil.Agent.Telemetry
{
    public sealed class GrpcException : Exception
    {
        public int GrpcStatus { get; private set; }
        public string GrpcMessage { get; private set; }
        public int HttpStatus { get; private set; }

        public GrpcException(int grpcStatus, string grpcMessage, int httpStatus)
            : base("gRPC error status=" + grpcStatus.ToString(CultureInfo.InvariantCulture) +
                   (string.IsNullOrEmpty(grpcMessage) ? "" : " message=" + grpcMessage) +
                   (httpStatus > 0 ? " http=" + httpStatus.ToString(CultureInfo.InvariantCulture) : ""))
        {
            GrpcStatus = grpcStatus;
            GrpcMessage = grpcMessage ?? string.Empty;
            HttpStatus = httpStatus;
        }
    }

    public sealed class UnaryCallResult
    {
        public byte[] Payload { get; set; }
        public int GrpcStatus { get; set; }
        public string GrpcMessage { get; set; }
        public int HttpStatus { get; set; }
        public Dictionary<string, string> Headers { get; set; }
        public Dictionary<string, string> Trailers { get; set; }
    }

    public sealed class H2GrpcClient : IDisposable
    {
        public const string TelemetryStreamRpcPath = "/sc.game.telemetry.v1.GameTelemetryService/TelemetryStream";
        public const string ListTriggerableActionsRpcPath = "/sc.game.telemetry.v1.GameTelemetryService/ListTriggerableActions";

        private const int MaxUnaryResponseBytes = 16 * 1024 * 1024;
        private const int MaxDecompressedPayloadBytes = 16 * 1024 * 1024;
        private const int MaxDecompressionRatio = 50;
        private const int RatioFloorBytes = 65536;
        private const int MaxStreamAccumBytes = MaxDecompressedPayloadBytes + 5;
        private const int CancelPollIntervalMs = 50;

        private readonly string _host;
        private readonly int _port;
        private readonly string _passphrase;
        private readonly Action<string> _onOutboundRpc;
        private readonly CancellationTokenSource _disposeCts = new CancellationTokenSource();

        private TcpClient _tcp;
        private NetworkStream _netStream;
        private HttpClient _httpClient;
        private int _streamAdopted;
        private volatile bool _closed;

        public H2GrpcClient(string host, int port, string passphrase)
            : this(host, port, passphrase, null)
        {
        }

        public H2GrpcClient(string host, int port, string passphrase, Action<string> onOutboundRpc)
        {
            string normalizedHost;
            string hostError;
            if (!GrpcHostValidator.TryValidateHost(host, out normalizedHost, out hostError))
            {
                throw new ArgumentException(hostError ?? "Invalid gRPC host.", "host");
            }
            if (port <= 0 || port > 65535) throw new ArgumentOutOfRangeException("port");
            _host = normalizedHost;
            _port = port;
            _passphrase = passphrase ?? string.Empty;
            _onOutboundRpc = onOutboundRpc;
        }

        public bool IsConnected
        {
            get
            {
                TcpClient tcp = _tcp;
                return !_closed && tcp != null && tcp.Connected;
            }
        }

        public static void ValidateRpcPath(string rpcPath)
        {
            if (string.IsNullOrEmpty(rpcPath) || rpcPath[0] != '/')
            {
                throw new ArgumentException("Invalid gRPC path.", "rpcPath");
            }
            if (!string.Equals(rpcPath, TelemetryStreamRpcPath, StringComparison.Ordinal) &&
                !string.Equals(rpcPath, ListTriggerableActionsRpcPath, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Forbidden RPC path rejected by strict read-only allowlist.");
            }
        }

        public void Connect(int connectTimeoutMs)
        {
            if (_tcp != null || _closed) throw new InvalidOperationException("Client is already connected or closed.");

            TcpClient tcp = new TcpClient();
            tcp.NoDelay = true;
            try
            {
                int timeout = connectTimeoutMs > 0 ? connectTimeoutMs : 5000;
                using (CancellationTokenSource timeoutCts = new CancellationTokenSource(timeout))
                using (CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token, timeoutCts.Token))
                {
                    try
                    {
                        IPAddress resolvedIp = GrpcHostValidator.ResolveAndValidateAsync(_host, linkedCts.Token).GetAwaiter().GetResult();
                        tcp.ConnectAsync(resolvedIp, _port, linkedCts.Token).AsTask().GetAwaiter().GetResult();
                    }
                    catch (OperationCanceledException)
                    {
                        try { tcp.Close(); } catch { }
                        if (timeoutCts.IsCancellationRequested && !_disposeCts.IsCancellationRequested)
                        {
                            throw new TimeoutException("Timed out connecting to " + _host + ":" + _port.ToString(CultureInfo.InvariantCulture));
                        }
                        throw new IOException("HTTP/2 connect canceled.");
                    }
                }

                _tcp = tcp;
                _netStream = tcp.GetStream();

                SocketsHttpHandler handler = new SocketsHttpHandler();
                handler.AutomaticDecompression = DecompressionMethods.None;
                handler.EnableMultipleHttp2Connections = false;
                handler.PooledConnectionLifetime = Timeout.InfiniteTimeSpan;
                handler.UseProxy = false;
                handler.ConnectCallback = AdoptConnectedStreamAsync;

                _httpClient = new HttpClient(handler, true);
                _httpClient.Timeout = Timeout.InfiniteTimeSpan;
                _httpClient.DefaultRequestVersion = HttpVersion.Version20;
                _httpClient.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;
            }
            catch
            {
                _closed = true;
                _netStream = null;
                _tcp = null;
                try { tcp.Close(); } catch { }
                throw;
            }
        }

        private ValueTask<Stream> AdoptConnectedStreamAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
        {
            if (_closed || _netStream == null)
            {
                return ValueTask.FromException<Stream>(new IOException("HTTP/2 connection is closed."));
            }
            if (Interlocked.Exchange(ref _streamAdopted, 1) != 0)
            {
                return ValueTask.FromException<Stream>(new IOException("HTTP/2 single connection already consumed."));
            }
            return new ValueTask<Stream>(_netStream);
        }

        public ListTriggerableActionsResponse ListTriggerableActions(out byte[] rawPayload, int timeoutMs)
        {
            byte[] reqBytes = ProtoWireDecoder.EncodeListTriggerableActionsRequest(new ListTriggerableActionsRequest());
            UnaryCallResult res = CallUnary(ListTriggerableActionsRpcPath, reqBytes, timeoutMs);
            rawPayload = res.Payload ?? new byte[0];
            return ProtoWireDecoder.DecodeListTriggerableActionsResponse(rawPayload, null);
        }

        public ListTriggerableActionsResponse ListTriggerableActions(int timeoutMs)
        {
            byte[] raw;
            return ListTriggerableActions(out raw, timeoutMs);
        }

        public UnaryCallResult CallUnary(string rpcPath, byte[] requestProtoBytes, int timeoutMs)
        {
            ValidateRpcPath(rpcPath);
            EnsureOpen();

            int effectiveTimeout = timeoutMs > 0 ? timeoutMs : 5000;
            using (CancellationTokenSource timeoutCts = new CancellationTokenSource(effectiveTimeout))
            using (CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token, timeoutCts.Token))
            using (HttpRequestMessage req = BuildGrpcRequest(rpcPath, requestProtoBytes))
            {
                try
                {
                    NotifyOutboundRpc(rpcPath);
                    using (HttpResponseMessage resp = _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, linkedCts.Token).GetAwaiter().GetResult())
                    {
                        Dictionary<string, string> headers = CopyHeaders(resp.Headers, resp.Content != null ? resp.Content.Headers : null, (int)resp.StatusCode);
                        ValidateGrpcContentType(resp);
                        string grpcEncoding = GetHeaderValue(headers, "grpc-encoding", "identity");

                        byte[] rawBytes;
                        using (Stream stream = resp.Content.ReadAsStreamAsync(linkedCts.Token).GetAwaiter().GetResult())
                        using (MemoryStream ms = new MemoryStream())
                        {
                            byte[] buffer = new byte[16384];
                            int totalRead = 0;
                            while (true)
                            {
                                int read = stream.ReadAsync(buffer, 0, buffer.Length, linkedCts.Token).GetAwaiter().GetResult();
                                if (read <= 0) break;
                                if (MaxUnaryResponseBytes - totalRead < read)
                                {
                                    throw new InvalidDataException("Unary gRPC response exceeds maximum supported size.");
                                }
                                ms.Write(buffer, 0, read);
                                totalRead += read;
                            }
                            rawBytes = ms.ToArray();
                        }

                        Dictionary<string, string> trailers = CopyHeaders(resp.TrailingHeaders, null, 0);
                        int httpStatus = (int)resp.StatusCode;
                        int grpcStatus;
                        string grpcMessage;
                        ValidateResponseStatus(trailers, headers, httpStatus, out grpcStatus, out grpcMessage);

                        byte[] msgPayload = null;
                        if (rawBytes.Length > 0)
                        {
                            int offset = 0;
                            if (!TryReadGrpcMessage(rawBytes, ref offset, rawBytes.Length, grpcEncoding, out msgPayload))
                            {
                                throw new InvalidDataException("Incomplete gRPC message in unary response.");
                            }
                        }

                        UnaryCallResult result = new UnaryCallResult();
                        result.Payload = msgPayload ?? new byte[0];
                        result.GrpcStatus = grpcStatus;
                        result.GrpcMessage = grpcMessage;
                        result.HttpStatus = httpStatus;
                        result.Headers = headers;
                        result.Trailers = trailers;
                        return result;
                    }
                }
                catch (OperationCanceledException)
                {
                    if (timeoutCts.IsCancellationRequested && !_disposeCts.IsCancellationRequested)
                    {
                        throw new TimeoutException("Unary RPC timed out: " + rpcPath);
                    }
                    throw new IOException("HTTP/2 connection is closed.");
                }
                catch (HttpRequestException ex)
                {
                    throw new IOException("HTTP/2 unary RPC failed: " + ex.Message, ex);
                }
            }
        }

        public void StreamTelemetry(Action<TelemetryStreamResponse, byte[]> onMessage, Func<bool> shouldStop)
        {
            if (onMessage == null) throw new ArgumentNullException("onMessage");
            StreamTelemetry(delegate(TelemetryStreamResponse resp, byte[] payload, IList<UnknownFieldObservation> unknown)
            {
                onMessage(resp, payload);
            }, shouldStop);
        }

        public void StreamTelemetry(Action<TelemetryStreamResponse, byte[], IList<UnknownFieldObservation>> onMessage, Func<bool> shouldStop)
        {
            if (onMessage == null) throw new ArgumentNullException("onMessage");
            byte[] reqBytes = ProtoWireDecoder.EncodeTelemetryStreamRequest(new TelemetryStreamRequest());
            List<UnknownFieldObservation> unknownBuf = new List<UnknownFieldObservation>(4);
            CallServerStream(TelemetryStreamRpcPath, reqBytes, delegate(byte[] payload)
            {
                unknownBuf.Clear();
                TelemetryStreamResponse decoded = ProtoWireDecoder.DecodeTelemetryStreamResponse(payload, unknownBuf);
                onMessage(decoded, payload, unknownBuf);
            }, shouldStop);
        }

        public void CallServerStream(string rpcPath, byte[] requestProtoBytes, Action<byte[]> onMessage, Func<bool> shouldStop)
        {
            ValidateRpcPath(rpcPath);
            if (onMessage == null) throw new ArgumentNullException("onMessage");
            EnsureOpen();

            using (CancellationTokenSource stopCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token))
            using (Timer pollTimer = CreateStopTimer(stopCts, shouldStop))
            using (HttpRequestMessage req = BuildGrpcRequest(rpcPath, requestProtoBytes))
            {
                if (shouldStop != null && shouldStop()) return;

                try
                {
                    NotifyOutboundRpc(rpcPath);
                    using (HttpResponseMessage resp = _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, stopCts.Token).GetAwaiter().GetResult())
                    {
                        Dictionary<string, string> headers = CopyHeaders(resp.Headers, resp.Content != null ? resp.Content.Headers : null, (int)resp.StatusCode);
                        ValidateGrpcContentType(resp);
                        string grpcEncoding = GetHeaderValue(headers, "grpc-encoding", "identity");

                        byte[] accum = new byte[65536];
                        int accumLen = 0;
                        byte[] readBuf = new byte[16384];

                        using (Stream stream = resp.Content.ReadAsStreamAsync(stopCts.Token).GetAwaiter().GetResult())
                        {
                            while (true)
                            {
                                if (shouldStop != null && shouldStop())
                                {
                                    stopCts.Cancel();
                                    return;
                                }

                                int read = stream.ReadAsync(readBuf, 0, readBuf.Length, stopCts.Token).GetAwaiter().GetResult();
                                if (read <= 0) break;
                                if (MaxStreamAccumBytes - accumLen < read)
                                {
                                    throw new InvalidDataException("gRPC stream frame buffer exceeds maximum supported size.");
                                }
                                EnsureCapacity(ref accum, accumLen + read);
                                Buffer.BlockCopy(readBuf, 0, accum, accumLen, read);
                                accumLen += read;

                                int offset = 0;
                                byte[] msgPayload;
                                while (TryReadGrpcMessage(accum, ref offset, accumLen, grpcEncoding, out msgPayload))
                                {
                                    onMessage(msgPayload);
                                    if (shouldStop != null && shouldStop())
                                    {
                                        stopCts.Cancel();
                                        return;
                                    }
                                }

                                if (offset > 0)
                                {
                                    int remaining = accumLen - offset;
                                    if (remaining > 0) Buffer.BlockCopy(accum, offset, accum, 0, remaining);
                                    accumLen = remaining;
                                }
                            }
                        }

                        Dictionary<string, string> trailers = CopyHeaders(resp.TrailingHeaders, null, 0);
                        int grpcStatus;
                        string grpcMessage;
                        ValidateResponseStatus(trailers, headers, (int)resp.StatusCode, out grpcStatus, out grpcMessage);
                    }
                }
                catch (OperationCanceledException)
                {
                    if (shouldStop != null && shouldStop())
                    {
                        return;
                    }
                    throw new IOException("HTTP/2 stream canceled.");
                }
                catch (HttpRequestException ex)
                {
                    if (shouldStop != null && shouldStop()) return;
                    throw new IOException("HTTP/2 stream RPC failed: " + ex.Message, ex);
                }
            }
        }

        private Timer CreateStopTimer(CancellationTokenSource stopCts, Func<bool> shouldStop)
        {
            if (shouldStop == null) return null;
            return new Timer(delegate(object state)
            {
                try
                {
                    if (_closed || shouldStop())
                    {
                        ((CancellationTokenSource)state).Cancel();
                    }
                }
                catch
                {
                }
            }, stopCts, CancelPollIntervalMs, CancelPollIntervalMs);
        }

        private HttpRequestMessage BuildGrpcRequest(string rpcPath, byte[] requestProtoBytes)
        {
            string uriHost = _host.IndexOf(':') >= 0 && !_host.StartsWith("[", StringComparison.Ordinal)
                ? "[" + _host + "]"
                : _host;
            Uri uri = new Uri("http://" + uriHost + ":" + _port.ToString(CultureInfo.InvariantCulture) + rpcPath);

            HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, uri);
            req.Version = HttpVersion.Version20;
            req.VersionPolicy = HttpVersionPolicy.RequestVersionExact;

            ByteArrayContent content = new ByteArrayContent(FrameGrpcMessage(requestProtoBytes ?? new byte[0]));
            content.Headers.ContentType = new MediaTypeHeaderValue("application/grpc");
            req.Content = content;

            req.Headers.TryAddWithoutValidation("grpc-accept-encoding", "identity, gzip");
            req.Headers.TryAddWithoutValidation("te", "trailers");
            if (!string.IsNullOrEmpty(_passphrase))
            {
                req.Headers.TryAddWithoutValidation("authorization", "Bearer " + _passphrase);
            }
            return req;
        }

        private void NotifyOutboundRpc(string rpcPath)
        {
            if (_onOutboundRpc != null) _onOutboundRpc(rpcPath);
        }

        private void EnsureOpen()
        {
            if (_httpClient == null) throw new InvalidOperationException("Client is not connected.");
            if (_closed) throw new IOException("HTTP/2 connection is closed.");
        }

        public void Dispose()
        {
            if (_closed) return;
            _closed = true;
            try { _disposeCts.Cancel(); } catch { }
            try { if (_httpClient != null) _httpClient.Dispose(); } catch { }
            try { if (_netStream != null) _netStream.Close(); } catch { }
            try { if (_tcp != null) _tcp.Close(); } catch { }
            try { _disposeCts.Dispose(); } catch { }
        }

        private static byte[] FrameGrpcMessage(byte[] protoBytes)
        {
            byte[] frame = new byte[5 + protoBytes.Length];
            frame[0] = 0x00;
            WriteUInt32BE(frame, 1, (uint)protoBytes.Length);
            if (protoBytes.Length > 0) Buffer.BlockCopy(protoBytes, 0, frame, 5, protoBytes.Length);
            return frame;
        }

        private static bool TryReadGrpcMessage(byte[] buf, ref int offset, int limit, string grpcEncoding, out byte[] payload)
        {
            payload = null;
            if (limit - offset < 5) return false;

            byte compressed = buf[offset];
            uint lenU = ReadUInt32BE(buf, offset + 1);
            if (lenU > MaxDecompressedPayloadBytes)
            {
                throw new InvalidDataException("gRPC message exceeds maximum supported size: " + lenU.ToString(CultureInfo.InvariantCulture));
            }
            int len = (int)lenU;
            if (limit - offset - 5 < len) return false;

            offset += 5;
            if (compressed == 0)
            {
                payload = new byte[len];
                if (len > 0) Buffer.BlockCopy(buf, offset, payload, 0, len);
            }
            else if (compressed == 1)
            {
                payload = DecompressGrpcPayload(buf, offset, len, grpcEncoding);
            }
            else
            {
                throw new InvalidDataException("Unsupported gRPC compressed flag: " + compressed.ToString(CultureInfo.InvariantCulture));
            }
            offset += len;
            return true;
        }

        internal static byte[] DecompressGrpcPayload(byte[] buf, int offset, int len, string grpcEncoding)
        {
            string enc = (grpcEncoding ?? string.Empty).Trim().ToLowerInvariant();
            if (enc.Length == 0 || enc == "identity")
            {
                if (len > MaxDecompressedPayloadBytes)
                    throw new InvalidDataException("gRPC payload exceeds maximum supported size.");
                byte[] copy = new byte[len];
                if (len > 0) Buffer.BlockCopy(buf, offset, copy, 0, len);
                return copy;
            }
            if (enc == "deflate")
            {
                int start = offset;
                int count = len;
                if (count >= 6 && (buf[start] & 0x0F) == 8)
                {
                    bool hasDict = (buf[start + 1] & 0x20) != 0;
                    int hdrLen = hasDict ? 6 : 2;
                    if (count > hdrLen + 4) { start += hdrLen; count -= hdrLen + 4; }
                }
                using (MemoryStream src = new MemoryStream(buf, start, count, false))
                using (DeflateStream ds = new DeflateStream(src, CompressionMode.Decompress))
                    return ReadAllBytesLimited(ds, MaxDecompressedPayloadBytes, len);
            }
            if (enc != "gzip")
                throw new InvalidDataException("Unsupported grpc-encoding: " + GrpcHostValidator.SanitizeHeaderMessage(enc, 64));

            using (MemoryStream src = new MemoryStream(buf, offset, len, false))
            using (GZipStream gz = new GZipStream(src, CompressionMode.Decompress))
                return ReadAllBytesLimited(gz, MaxDecompressedPayloadBytes, len);
        }

        private static byte[] ReadAllBytesLimited(Stream src, int maxBytes, int compressedLen)
        {
            using (MemoryStream dst = new MemoryStream())
            {
                byte[] buffer = new byte[16384];
                int total = 0;
                while (true)
                {
                    int read = src.Read(buffer, 0, buffer.Length);
                    if (read <= 0) break;
                    if (maxBytes - total < read)
                        throw new InvalidDataException("Decompressed gRPC payload exceeds maximum supported size.");
                    total += read;
                    if (total > RatioFloorBytes && compressedLen > 0 && total > (long)compressedLen * MaxDecompressionRatio)
                        throw new InvalidDataException("Decompressed gRPC payload exceeds maximum compression ratio.");
                    dst.Write(buffer, 0, read);
                }
                return dst.ToArray();
            }
        }

        private static void ValidateGrpcContentType(HttpResponseMessage resp)
        {
            if ((int)resp.StatusCode != 200) return;
            string mediaType = resp.Content?.Headers?.ContentType?.MediaType;
            if (string.IsNullOrEmpty(mediaType) || !mediaType.StartsWith("application/grpc", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid gRPC Content-Type: " + GrpcHostValidator.SanitizeHeaderMessage(mediaType, 64));
        }

        private static Dictionary<string, string> CopyHeaders(HttpHeaders h1, HttpHeaders h2, int httpStatus)
        {
            Dictionary<string, string> dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (httpStatus > 0) dict[":status"] = httpStatus.ToString(CultureInfo.InvariantCulture);
            AddHeaderValues(dict, h1);
            AddHeaderValues(dict, h2);
            return dict;
        }

        private static void AddHeaderValues(Dictionary<string, string> dict, HttpHeaders headers)
        {
            if (headers == null) return;
            foreach (KeyValuePair<string, IEnumerable<string>> kv in headers)
            {
                dict[kv.Key] = string.Join(",", kv.Value);
            }
        }

        private static string GetHeaderValue(Dictionary<string, string> headers, string key, string fallback)
        {
            string val;
            return headers.TryGetValue(key, out val) && !string.IsNullOrEmpty(val) ? val : fallback;
        }

        private static void ValidateResponseStatus(
            Dictionary<string, string> trailers,
            Dictionary<string, string> headers,
            int httpStatus,
            out int grpcStatus,
            out string grpcMessage)
        {
            grpcMessage = string.Empty;
            string s;
            if (trailers.TryGetValue("grpc-status", out s) || headers.TryGetValue("grpc-status", out s))
            {
                if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out grpcStatus))
                {
                    grpcStatus = 2;
                }
                string m;
                if (trailers.TryGetValue("grpc-message", out m) || headers.TryGetValue("grpc-message", out m))
                {
                    grpcMessage = GrpcHostValidator.SanitizeHeaderMessage(UriUnescapeSafe(m), 1024);
                }
                if (grpcStatus != 0) throw new GrpcException(grpcStatus, grpcMessage, httpStatus);
                return;
            }
            grpcStatus = 0;
            if (httpStatus != 0 && httpStatus != 200)
            {
                throw new GrpcException(2, "HTTP status " + httpStatus.ToString(CultureInfo.InvariantCulture), httpStatus);
            }
        }

        private static string UriUnescapeSafe(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            try { return Uri.UnescapeDataString(s); }
            catch { return s; }
        }

        private static void EnsureCapacity(ref byte[] buf, int required)
        {
            if (buf.Length >= required) return;
            int next = buf.Length * 2;
            while (next < required) next *= 2;
            byte[] grown = new byte[next];
            Buffer.BlockCopy(buf, 0, grown, 0, buf.Length);
            buf = grown;
        }

        private static void WriteUInt32BE(byte[] buf, int offset, uint val)
        {
            buf[offset] = (byte)((val >> 24) & 0xFF);
            buf[offset + 1] = (byte)((val >> 16) & 0xFF);
            buf[offset + 2] = (byte)((val >> 8) & 0xFF);
            buf[offset + 3] = (byte)(val & 0xFF);
        }

        private static uint ReadUInt32BE(byte[] buf, int offset)
        {
            return ((uint)buf[offset] << 24) |
                   ((uint)buf[offset + 1] << 16) |
                   ((uint)buf[offset + 2] << 8) |
                   buf[offset + 3];
        }
    }
}
