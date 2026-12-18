using System;
using System.Collections.Generic;

namespace Glx.GraphicsDebug.Core
{
    public sealed class LogEntry
    {
        public DateTime Time;
        public string Type;
        public string Message;
        public string StackTrace;

        public LogEntry()
        {
        }

        public LogEntry(DateTime time, string type, string message, string stackTrace = null)
        {
            Time = time;
            Type = type;
            Message = message;
            StackTrace = stackTrace;
        }
    }

    public sealed class LogRingBuffer
    {
        private readonly object _gate = new object();
        private readonly LogEntry[] _entries;
        private int _next;
        private int _count;

        public int Capacity { get { return _entries.Length; } }
        public int Count
        {
            get
            {
                lock (_gate)
                {
                    return _count;
                }
            }
        }

        public LogRingBuffer(int capacity)
        {
            if (capacity <= 0)
            {
                throw new ArgumentOutOfRangeException("capacity");
            }
            _entries = new LogEntry[capacity];
        }

        public void Add(LogEntry entry)
        {
            if (entry == null)
            {
                return;
            }
            lock (_gate)
            {
                _entries[_next] = entry;
                _next = (_next + 1) % _entries.Length;
                if (_count < _entries.Length)
                {
                    _count++;
                }
            }
        }

        public void Enqueue(DateTime time, string type, string message, string stackTrace = null)
        {
            Add(new LogEntry(time, type, message, stackTrace));
        }

        public IReadOnlyList<LogEntry> Snapshot()
        {
            lock (_gate)
            {
                List<LogEntry> result = new List<LogEntry>(_count);
                int start = (_next - _count + _entries.Length) % _entries.Length;
                for (int i = 0; i < _count; ++i)
                {
                    result.Add(_entries[(start + i) % _entries.Length]);
                }
                return result;
            }
        }

        public void Clear()
        {
            lock (_gate)
            {
                Array.Clear(_entries, 0, _entries.Length);
                _next = 0;
                _count = 0;
            }
        }
    }
}
