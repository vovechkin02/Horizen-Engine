using System.Collections.Generic;
using Horizen.Core;

namespace Horizen.Tests
{
    /// <summary>Captures diagnostics without writing Unity error logs.</summary>
    internal sealed class RecordingGameLog : IGameLog
    {
        public List<string> Entries { get; } = new List<string>();
        public List<string> Errors { get; } = new List<string>();

        public void Info(string message) => Entries.Add(message);
        public void Warning(string message) => Entries.Add(message);
        public void Error(string message) => Errors.Add(message);
    }
}
