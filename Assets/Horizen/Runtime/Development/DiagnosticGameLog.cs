using System;
using System.Collections.Generic;
using Horizen.Core;

namespace Horizen.Development
{
    /// <summary>Forwards game logs unchanged while retaining a bounded VM-local diagnostic history.</summary>
    internal sealed class DiagnosticGameLog : IGameLog
    {
        private const int Capacity = 128;
        private readonly IGameLog target;
        private readonly Queue<Entry> entries = new Queue<Entry>();
        internal DiagnosticGameLog(IGameLog target) { this.target = target ?? throw new ArgumentNullException(nameof(target)); }
        internal IEnumerable<Entry> Entries => entries;
        internal void Clear() => entries.Clear();
        public void Info(string message) { Record("info", message); target.Info(message); }
        public void Warning(string message) { Record("warning", message); target.Warning(message); }
        public void Error(string message) { Record("error", message); target.Error(message); }
        private void Record(string level, string message)
        {
            if (entries.Count >= Capacity) entries.Dequeue();
            message ??= "";
            entries.Enqueue(new Entry(level, message.Length <= 4096 ? message : message.Substring(0, 4096), DateTime.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture)));
        }
        internal sealed class Entry
        {
            internal readonly string Level, Message, Timestamp;
            internal Entry(string level, string message, string timestamp) { Level = level; Message = message; Timestamp = timestamp; }
        }
    }
}
