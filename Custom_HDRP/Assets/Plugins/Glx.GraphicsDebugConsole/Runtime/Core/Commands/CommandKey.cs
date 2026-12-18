using System;

namespace Glx.GraphicsDebug.Core
{
    public readonly struct CommandKey : IEquatable<CommandKey>
    {
        public string Value { get; }

        public CommandKey(string value)
        {
            Value = value ?? string.Empty;
        }

        public bool Equals(CommandKey other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is CommandKey && Equals((CommandKey)obj);
        }

        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(Value);
        }

        public override string ToString()
        {
            return Value;
        }

        public static implicit operator CommandKey(string value)
        {
            return new CommandKey(value);
        }

        public static implicit operator string(CommandKey key)
        {
            return key.Value;
        }
    }
}
