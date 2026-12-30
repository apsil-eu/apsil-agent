using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Apsil.Agent.Common
{
    public interface ITelemetrySink : IDisposable
    {
        void OnFrame(UnifiedTelemetryFrame frame);
        void Flush();
    }

    public sealed class JsonlFileSink : ITelemetrySink
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly object _lock = new object();
        private readonly bool _flushEveryFrame;
        private FileStream _stream;
        private StreamWriter _writer;
        private bool _disposed;

        public string FilePath { get; private set; }

        public JsonlFileSink(string filePath, bool flushEveryFrame)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("File path must not be empty.", "filePath");
            }
            FilePath = filePath;
            _flushEveryFrame = flushEveryFrame;

            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            try
            {
                _stream = new FileStream(filePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                _writer = new StreamWriter(_stream, Utf8NoBom, 16384);
                _writer.NewLine = "\n";
            }
            catch
            {
                if (_writer != null) { try { _writer.Dispose(); } catch { } _writer = null; }
                if (_stream != null) { try { _stream.Dispose(); } catch { } _stream = null; }
                throw;
            }
        }

        public static JsonlFileSink CreateTimestamped(string outputDir, string filePrefix, bool flushEveryFrame)
        {
            string dir = string.IsNullOrWhiteSpace(outputDir) ? "captures" : outputDir.Trim();
            string prefix = string.IsNullOrWhiteSpace(filePrefix) ? "apsil_replay" : filePrefix.Trim();
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            DateTime now = DateTime.UtcNow;
            string baseName = prefix + "_" + now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string candidate = Path.Combine(dir, baseName + ".jsonl");
            if (File.Exists(candidate))
            {
                string msName = prefix + "_" + now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
                candidate = Path.Combine(dir, msName + ".jsonl");
                int idx = 1;
                while (File.Exists(candidate))
                {
                    candidate = Path.Combine(dir, msName + "_" + idx.ToString(CultureInfo.InvariantCulture) + ".jsonl");
                    idx++;
                }
            }
            return new JsonlFileSink(candidate, flushEveryFrame);
        }

        public void OnFrame(UnifiedTelemetryFrame frame)
        {
            if (frame == null) return;
            string line = frame.ToJsonLine();
            lock (_lock)
            {
                if (_disposed || _writer == null) return;
                _writer.WriteLine(line);
                if (_flushEveryFrame) _writer.Flush();
            }
        }

        public void Flush()
        {
            lock (_lock)
            {
                if (_disposed || _writer == null) return;
                _writer.Flush();
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                if (_writer != null)
                {
                    try { _writer.Flush(); }
                    catch (IOException) { }
                    catch (ObjectDisposedException) { }
                    _writer.Dispose();
                    _writer = null;
                }
                if (_stream != null)
                {
                    _stream.Dispose();
                    _stream = null;
                }
            }
        }
    }

    public sealed class CompositeSink : ITelemetrySink
    {
        private readonly ITelemetrySink[] _sinks;
        private readonly Action<Exception> _onSinkError;
        private bool _disposed;

        public CompositeSink(params ITelemetrySink[] sinks) : this(sinks, null) { }

        public CompositeSink(IEnumerable<ITelemetrySink> sinks, Action<Exception> onSinkError)
        {
            _onSinkError = onSinkError;
            if (sinks == null) { _sinks = new ITelemetrySink[0]; return; }
            List<ITelemetrySink> list = new List<ITelemetrySink>();
            foreach (ITelemetrySink s in sinks) if (s != null) list.Add(s);
            _sinks = list.ToArray();
        }

        public void OnFrame(UnifiedTelemetryFrame frame)
        {
            if (_disposed || frame == null) return;
            for (int i = 0; i < _sinks.Length; i++)
            {
                try { _sinks[i].OnFrame(frame); }
                catch (Exception ex) { NotifyError(ex); }
            }
        }

        public void Flush()
        {
            if (_disposed) return;
            for (int i = 0; i < _sinks.Length; i++)
            {
                try { _sinks[i].Flush(); }
                catch (Exception ex) { NotifyError(ex); }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            for (int i = 0; i < _sinks.Length; i++)
            {
                try { _sinks[i].Dispose(); }
                catch (Exception ex) { NotifyError(ex); }
            }
        }

        private void NotifyError(Exception ex)
        {
            if (_onSinkError != null) { try { _onSinkError(ex); } catch { } }
        }
    }

    public sealed class InMemoryRingSink : ITelemetrySink
    {
        private readonly object _lock = new object();
        private readonly UnifiedTelemetryFrame[] _buffer;
        private int _head;
        private int _count;

        public InMemoryRingSink(int capacity)
        {
            if (capacity < 1) capacity = 1;
            _buffer = new UnifiedTelemetryFrame[capacity];
        }

        public int Count
        {
            get { lock (_lock) { return _count; } }
        }

        public void OnFrame(UnifiedTelemetryFrame frame)
        {
            if (frame == null) return;
            lock (_lock)
            {
                int idx = (_head + _count) % _buffer.Length;
                _buffer[idx] = frame;
                if (_count == _buffer.Length) _head = (_head + 1) % _buffer.Length;
                else _count++;
            }
        }

        public IList<UnifiedTelemetryFrame> Snapshot()
        {
            lock (_lock)
            {
                UnifiedTelemetryFrame[] copy = new UnifiedTelemetryFrame[_count];
                for (int i = 0; i < _count; i++) copy[i] = _buffer[(_head + i) % _buffer.Length];
                return copy;
            }
        }

        public void Flush() { }
        public void Dispose() { }
    }
}
