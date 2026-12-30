using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Apsil.Agent.Common;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.Tests
{
    public static class V078W5ArchitectureTests
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        private static readonly HashSet<string> LegacyExemptFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "BinaryDeltaReplaySink.cs",
            "ProtoWireDecoder.cs",
            "LiveProtoCodec.cs",
            "ProtoModels.cs",
            "DisplayInfoParser.cs",
            "WinRtDisplayInfoOcrEngine.cs",
            "MiniCnnModel.cs"
        };

        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V078.H2GrpcClientNativeHttp2RoundTripAuthAndGzip", delegate()
            {
                TestH2GrpcClientNativeHttp2(repoRoot);
            });

            ctx.Run("V078.NamespaceUnificationZeroLegacy" + "ScCic" + "Replay", delegate()
            {
                TestZeroLegacyNamespace(repoRoot);
            });

            ctx.Run("V078.ZeroNonExemptOversizeFilesAndCompactH2Client", delegate()
            {
                TestOversizeHygiene(repoRoot);
            });
        }

        private static void TestH2GrpcClientNativeHttp2(string repoRoot)
        {
            string h2Path = Path.Combine(repoRoot, @"src\Telemetry\H2GrpcClient.cs");
            string h2Src = File.ReadAllText(h2Path, Utf8);
            if (h2Src.IndexOf("SocketsHttpHandler", StringComparison.Ordinal) < 0)
                throw new InvalidOperationException("H2GrpcClient.cs must use native SocketsHttpHandler.");
            if (h2Src.IndexOf("HpackEncoder", StringComparison.Ordinal) >= 0 ||
                h2Src.IndexOf("HpackDecoder", StringComparison.Ordinal) >= 0 ||
                h2Src.IndexOf("HpackHuffman", StringComparison.Ordinal) >= 0)
            {
                throw new InvalidOperationException("H2GrpcClient.cs must not contain legacy custom HPACK/Huffman classes.");
            }

            // 1) Standard unary + stream + auth rejection (grpc-status=16)
            const string pass = "v078-h2c-pass";
            using (MockH2Server server = new MockH2Server(pass, null, null, 25))
            {
                using (H2GrpcClient client = new H2GrpcClient("127.0.0.1", server.Port, pass))
                {
                    client.Connect(3000);
                    ListTriggerableActionsResponse actions = client.ListTriggerableActions(2500);
                    if (actions == null || actions.Actions == null || actions.Actions.Count == 0)
                        throw new InvalidOperationException("Expected non-empty ListTriggerableActions over native h2c.");

                    int gotFrames = 0;
                    client.StreamTelemetry(
                        delegate(TelemetryStreamResponse resp, byte[] raw)
                        {
                            if (resp != null && resp.Header != null) gotFrames++;
                        },
                        delegate() { return gotFrames >= 2; });
                    if (gotFrames < 2)
                        throw new InvalidOperationException("Expected >= 2 stream frames over native h2c, got " + gotFrames);
                }

                using (H2GrpcClient badClient = new H2GrpcClient("127.0.0.1", server.Port, "wrong-pass"))
                {
                    badClient.Connect(3000);
                    bool gotStatus16 = false;
                    try
                    {
                        badClient.ListTriggerableActions(2500);
                    }
                    catch (GrpcException gex)
                    {
                        gotStatus16 = (gex.GrpcStatus == 16);
                    }
                    if (!gotStatus16)
                        throw new InvalidOperationException("Expected GrpcException status=16 on wrong passphrase.");
                }
            }

            // 2) Gzip-compressed gRPC unary response over native HTTP/2 h2c
            ListTriggerableActionsResponse expected = new ListTriggerableActionsResponse();
            TriggerableAction act = new TriggerableAction();
            act.ActionName = "v_gzip_probe";
            act.Category = "test_category";
            expected.Actions.Add(act);
            byte[] plainProto = ProtoWireDecoder.EncodeListTriggerableActionsResponse(expected);
            byte[] gzBytes;
            using (MemoryStream ms = new MemoryStream())
            {
                using (GZipStream gz = new GZipStream(ms, CompressionMode.Compress, true))
                {
                    gz.Write(plainProto, 0, plainProto.Length);
                }
                gzBytes = ms.ToArray();
            }
            byte[] gzGrpcFrame = new byte[5 + gzBytes.Length];
            gzGrpcFrame[0] = 0x01;
            gzGrpcFrame[1] = (byte)((gzBytes.Length >> 24) & 0xFF);
            gzGrpcFrame[2] = (byte)((gzBytes.Length >> 16) & 0xFF);
            gzGrpcFrame[3] = (byte)((gzBytes.Length >> 8) & 0xFF);
            gzGrpcFrame[4] = (byte)(gzBytes.Length & 0xFF);
            Buffer.BlockCopy(gzBytes, 0, gzGrpcFrame, 5, gzBytes.Length);

            using (MockH2Server gzServer = new MockH2Server(delegate(MockH2Connection conn)
            {
                conn.Handshake(true);
                MockH2Frame hdr = conn.ReadFrame();
                while (hdr.Type == 0x04 || hdr.Type == 0x08 || hdr.Type == 0x02) hdr = conn.ReadFrame();
                conn.ReadToStreamEnd(hdr.StreamId);

                conn.SendFrame(0x01, 0x04, hdr.StreamId, MockH2Server.EncodePlainHeaders(new KeyValuePair<string, string>[]
                {
                    new KeyValuePair<string, string>(":status", "200"),
                    new KeyValuePair<string, string>("content-type", "application/grpc"),
                    new KeyValuePair<string, string>("grpc-encoding", "gzip")
                }));
                conn.SendFrame(0x00, 0x00, hdr.StreamId, gzGrpcFrame);
                conn.SendFrame(0x01, 0x05, hdr.StreamId, MockH2Server.EncodePlainHeaders(new KeyValuePair<string, string>[]
                {
                    new KeyValuePair<string, string>("grpc-status", "0")
                }));
            }))
            {
                using (H2GrpcClient client = new H2GrpcClient("127.0.0.1", gzServer.Port, pass))
                {
                    client.Connect(3000);
                    ListTriggerableActionsResponse decoded = client.ListTriggerableActions(2500);
                    if (decoded == null || decoded.Actions == null || decoded.Actions.Count != 1 ||
                        !string.Equals(decoded.Actions[0].ActionName, "v_gzip_probe", StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException("Gzip-compressed gRPC unary round-trip failed over native h2c.");
                    }
                }
            }
        }

        private static void TestZeroLegacyNamespace(string repoRoot)
        {
            string legacyToken = "ScCic" + "Replay";
            string[] dirs = new string[] { "src", "restricted", "tests" };
            for (int d = 0; d < dirs.Length; d++)
            {
                string fullDir = Path.Combine(repoRoot, dirs[d]);
                if (!Directory.Exists(fullDir)) continue;
                string[] files = Directory.GetFiles(fullDir, "*.cs", SearchOption.AllDirectories);
                for (int i = 0; i < files.Length; i++)
                {
                    string text = File.ReadAllText(files[i], Utf8);
                    if (text.IndexOf(legacyToken, StringComparison.Ordinal) >= 0)
                    {
                        throw new InvalidOperationException("Legacy namespace token found in " + files[i]);
                    }
                }
            }

            string[] csprojs = Directory.GetFiles(repoRoot, "*.csproj", SearchOption.TopDirectoryOnly);
            for (int i = 0; i < csprojs.Length; i++)
            {
                string text = File.ReadAllText(csprojs[i], Utf8);
                if (text.IndexOf(legacyToken, StringComparison.Ordinal) >= 0)
                {
                    throw new InvalidOperationException("Legacy namespace token found in " + csprojs[i]);
                }
            }
        }

        private static void TestOversizeHygiene(string repoRoot)
        {
            string h2Path = Path.Combine(repoRoot, @"src\Telemetry\H2GrpcClient.cs");
            int h2Loc = File.ReadAllLines(h2Path).Length;
            if (h2Loc > 650)
                throw new InvalidOperationException("H2GrpcClient.cs exceeds 650 LOC: " + h2Loc);

            string[] dirs = new string[] { "src" };
            for (int d = 0; d < dirs.Length; d++)
            {
                string fullDir = Path.Combine(repoRoot, dirs[d]);
                if (!Directory.Exists(fullDir)) continue;
                string[] files = Directory.GetFiles(fullDir, "*.cs", SearchOption.AllDirectories);
                for (int i = 0; i < files.Length; i++)
                {
                    string name = Path.GetFileName(files[i]);
                    if (LegacyExemptFiles.Contains(name)) continue;
                    int loc = File.ReadAllLines(files[i]).Length;
                    if (loc > 650)
                    {
                        throw new InvalidOperationException("Non-exempt file exceeds 650 LOC (" + loc + "): " + files[i]);
                    }
                }
            }
        }
    }
}
