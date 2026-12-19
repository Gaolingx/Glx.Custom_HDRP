using System;
using System.Collections.Generic;

namespace Glx.GraphicsDebug.Core
{
    public sealed class CommandCoalescer
    {
        private sealed class Entry
        {
            public DebugCommand Command;
            public long Order;
        }

        private readonly List<Entry> _entries = new List<Entry>();
        private long _nextOrder;

        public int Count
        {
            get { return _entries.Count; }
        }

        public void Enqueue(DebugCommand command)
        {
            if (command.Kind == CommandKind.SwitchQualityPreset)
            {
                RemovePendingRpEdits();
            }
            else if (command.Kind == CommandKind.RestoreRpOriginal)
            {
                RemovePendingRpEdits(command.Phase);
            }

            if (command.Kind != CommandKind.ApplyRpEdits && !string.IsNullOrEmpty(command.Key))
            {
                for (int i = _entries.Count - 1; i >= 0; --i)
                {
                    Entry entry = _entries[i];
                    if (entry.Command.Phase == command.Phase && string.Equals(entry.Command.Key, command.Key, StringComparison.Ordinal))
                    {
                        _entries.RemoveAt(i);
                        break;
                    }
                }
            }

            _entries.Add(new Entry { Command = command, Order = _nextOrder++ });
        }

        private static readonly DebugCommand[] EmptyCommands = Array.Empty<DebugCommand>();

        public IReadOnlyList<DebugCommand> DrainPhase(CommandPhase phase)
        {
            int count = _entries.Count;
            if (count == 0)
            {
                return EmptyCommands;
            }
            int matchCount = 0;
            for (int i = 0; i < count; ++i)
            {
                if (_entries[i].Command.Phase == phase)
                {
                    matchCount++;
                }
            }
            if (matchCount == 0)
            {
                return EmptyCommands;
            }
            List<DebugCommand> result = new List<DebugCommand>(matchCount);
            for (int i = 0; i < _entries.Count;)
            {
                if (_entries[i].Command.Phase == phase)
                {
                    result.Add(_entries[i].Command);
                    _entries.RemoveAt(i);
                }
                else
                {
                    ++i;
                }
            }
            return result;
        }

        public IReadOnlyList<DebugCommand> Drain(CommandPhase phase)
        {
            return DrainPhase(phase);
        }

        public IReadOnlyList<DebugCommand> DrainAll()
        {
            List<Entry> selected = new List<Entry>(_entries);
            _entries.Clear();
            selected.Sort((a, b) =>
            {
                int phase = a.Command.Phase.CompareTo(b.Command.Phase);
                return phase != 0 ? phase : a.Order.CompareTo(b.Order);
            });
            List<DebugCommand> result = new List<DebugCommand>(selected.Count);
            for (int i = 0; i < selected.Count; ++i)
            {
                result.Add(selected[i].Command);
            }
            return result;
        }

        public void Clear()
        {
            _entries.Clear();
        }

        private void RemovePendingRpEdits()
        {
            for (int i = _entries.Count - 1; i >= 0; --i)
            {
                CommandKind kind = _entries[i].Command.Kind;
                if (kind == CommandKind.EditRpField)
                {
                    _entries.RemoveAt(i);
                }
            }
        }

        private void RemovePendingRpEdits(CommandPhase phase)
        {
            for (int i = _entries.Count - 1; i >= 0; --i)
            {
                Entry entry = _entries[i];
                if (entry.Command.Phase == phase && IsRpEdit(entry.Command.Kind))
                {
                    _entries.RemoveAt(i);
                }
            }
        }

        private static bool IsRpEdit(CommandKind kind)
        {
            return kind == CommandKind.EditRpField || kind == CommandKind.ApplyRpEdits;
        }
    }
}
