using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Linq;
using System.Text.RegularExpressions;
using Horizen.Lifetimes;
using Horizen.Networking;
using Horizen.Persistence;
using Horizen.Scripting.Modules;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Development
{
    /// <summary>Editor-only module reload and cooperative coroutine checkpoints. No arbitrary evaluator.</summary>
    internal sealed class DevelopmentSession : IDisposable
    {
        private readonly Script script;
        private readonly LuaScheduler scheduler;
        private readonly ResourceScope root;
        private readonly LuaModuleCache modules;
        private readonly HashSet<string> breakpoints = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<(string Source, int Line)> sourceBreakpoints = new HashSet<(string, int)>();
        private string[] watchNames = Array.Empty<string>();
        private DynValue apiContracts;
        private Func<string> reportExporter;
        private readonly Dictionary<int, Pause> pauses = new Dictionary<int, Pause>();
        private readonly int threadId = Thread.CurrentThread.ManagedThreadId;
        private bool disposed, step;
        private int nextId;
        internal bool Available => !disposed && Thread.CurrentThread.ManagedThreadId == threadId && Application.isEditor && !NetworkAuthority.SessionActive;

        internal DevelopmentSession(Script script, LuaScheduler scheduler, ResourceScope root, LuaModuleCache modules)
        {
            this.script = script;
            this.scheduler = scheduler;
            this.root = root;
            this.modules = modules;
        }

        internal void Register()
        {
            var table = new Table(script);
            script.Globals.Set("DebugTools", DynValue.NewTable(table));
            Bind(table, "isAvailable", 0, 0, a => DynValue.NewBoolean(Available));
            Bind(table, "checkpoint", 1, 2, (context, a) => Checkpoint(context, String(a[0]), a.Count == 2 ? a[1] : DynValue.Nil));
            if (Application.isEditor)
            {
                DevelopmentControl.Add(this);
                root.Track(this);
            }
        }

        private DynValue Checkpoint(ScriptExecutionContext context, string name, DynValue locals)
        {
            var owner = scheduler.CurrentScope ?? root;
            if (!Available) return scheduler.Token(scheduler.CreateOperation(owner, op => op.Complete(DynValue.False)));
            var location = context.CallingLocation;
            var source = location != null && location.SourceIdx >= 0 ? script.GetSourceCode(location.SourceIdx)?.Name ?? "" : "";
            var line = location?.FromLine ?? 0;
            if (!step && !breakpoints.Contains(name) && !sourceBreakpoints.Contains((source, line)))
                return scheduler.Token(scheduler.CreateOperation(owner, op => op.Complete(DynValue.False)));
            if (pauses.Count >= 32) throw new ScriptRuntimeException("Too many suspended checkpoints.");
            var data = LuaDataCodec.Encode(locals);
            if (data.Length > 65536) throw new ScriptRuntimeException("Checkpoint state is too large.");
            var id = checked(++nextId);
            var watches = new StringBuilder();
            foreach (var symbol in watchNames)
            {
                watches.Append(symbol).Append(" = ");
                try
                {
                    var value = context.EvaluateSymbolByName(symbol);
                    if (value == null || value.IsNil()) watches.Append("nil or unavailable");
                    else if (value.Type == DataType.Boolean || value.Type == DataType.Number || value.Type == DataType.String)
                    {
                        var preview = Preview(value);
                        watches.Append(preview.Substring(0, Math.Min(256, preview.Length)));
                    }
                    else watches.Append("<").Append(value.Type).Append(">");
                }
                catch { watches.Append("<unavailable>"); }
                watches.AppendLine();
            }
            var stack = new StringBuilder();
            try
            {
                var coroutine = context.GetCallingCoroutine();
                if (coroutine != null)
                    foreach (var frame in coroutine.GetStackTrace(0, location).Take(32))
                        stack.Append(frame.Name).Append(" — ").Append(frame.Location?.FormatLocation(script, true) ?? "[native]").AppendLine();
            }
            catch { stack.AppendLine("Stack unavailable."); }
            var pause = new Pause(id, name, Preview(LuaDataCodec.Decode(script, data)), source, line, watches.ToString(), stack.ToString());
            var operation = scheduler.CreateOperation(owner, op =>
            {
                if (!Available || pause.Resumed) op.Complete(DynValue.True);
            }, () => pauses.Remove(id));
            pauses.Add(id, pause);
            step = false;
            return scheduler.Token(operation);
        }

        private static string Preview(DynValue value)
        {
            var text = new StringBuilder();
            void Append(DynValue item, int depth)
            {
                if (text.Length >= 8192) return;
                if (item.Type != DataType.Table)
                {
                    var scalar = item.Type == DataType.String ? item.String : item.ToString();
                    text.Append(scalar.Substring(0, Math.Min(scalar.Length, 8192 - text.Length)));
                    return;
                }
                if (depth >= 8) { text.Append("{...}"); return; }
                text.Append("{");
                foreach (var pair in item.Table.Pairs)
                {
                    if (text.Length >= 8192) break;
                    text.Append('\n').Append(' ', (depth + 1) * 2);
                    Append(pair.Key, depth + 1); text.Append(" = ");
                    Append(pair.Value, depth + 1);
                }
                text.Append('\n').Append(' ', depth * 2).Append('}');
            }
            Append(value, 0);
            return text.ToString();
        }

        internal void SetBreakpoint(string name, bool enabled)
        {
            RequireAvailable();
            if (string.IsNullOrWhiteSpace(name) || name.Length > 512) throw new ArgumentException("Invalid checkpoint name.");
            if (!enabled) breakpoints.Remove(name);
            else
            {
                if (breakpoints.Count >= 128 && !breakpoints.Contains(name)) throw new InvalidOperationException("Breakpoint capacity exceeded.");
                breakpoints.Add(name);
            }
        }

        internal void SetSourceBreakpoint(string source, int line, bool enabled)
        {
            RequireAvailable();
            if (string.IsNullOrWhiteSpace(source) || source.Length > 512 || line < 1) throw new ArgumentException("Expected a source name and positive line number.");
            var key = (source, line);
            if (!enabled) sourceBreakpoints.Remove(key);
            else
            {
                if (sourceBreakpoints.Count >= 128 && !sourceBreakpoints.Contains(key)) throw new InvalidOperationException("Source breakpoint capacity exceeded.");
                sourceBreakpoints.Add(key);
            }
        }

        internal (string Source, int Line)[] SourceBreakpoints() => sourceBreakpoints.OrderBy(x => x.Source, StringComparer.Ordinal).ThenBy(x => x.Line).ToArray();

        internal void SetWatchNames(string[] names)
        {
            RequireAvailable();
            if (names == null || names.Length > 24 || names.Any(name => name == null || name.Length > 64 || !Regex.IsMatch(name, @"\A[A-Za-z_][A-Za-z0-9_]*\z")))
                throw new ArgumentException("Expected up to 24 simple Lua symbol names.");
            watchNames = names.Distinct(StringComparer.Ordinal).ToArray();
        }

        internal void SetReportExporter(Func<string> exporter) => reportExporter = exporter;
        internal string ExportReport()
        {
            RequireAvailable();
            return reportExporter?.Invoke() ?? throw new InvalidOperationException("Diagnostics unavailable.");
        }

        internal void SetApiContracts(DynValue contracts) => apiContracts = contracts;
        internal string ExportDefinitions()
        {
            RequireAvailable();
            return LuaDefinitionWriter.Generate(apiContracts);
        }

        internal string[] Breakpoints() => new List<string>(breakpoints).ToArray();
        internal DevelopmentControl.CheckpointInfo[] Pauses()
        {
            var list = new List<DevelopmentControl.CheckpointInfo>();
            foreach (var pause in pauses.Values)
                if (!pause.Resumed) list.Add(new DevelopmentControl.CheckpointInfo(pause.Id, pause.Name, pause.Data, pause.Source, pause.Line, pause.Watches, pause.Stack));
            return list.ToArray();
        }

        internal void Resume(int id, bool nextCheckpoint)
        {
            RequireAvailable();
            if (!pauses.TryGetValue(id, out var pause) || pause.Resumed) throw new InvalidOperationException("Checkpoint is no longer suspended.");
            step = nextCheckpoint;
            pause.Resumed = true;
        }

        internal void Reload(string module, string source)
        {
            RequireAvailable();
            modules.Replace(script, module, source);
        }

        private void RequireAvailable()
        {
            if (!Available) throw new InvalidOperationException("Development controls are available only in offline Editor sessions.");
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            DevelopmentControl.Remove(this);
            breakpoints.Clear();
            sourceBreakpoints.Clear();
            watchNames = Array.Empty<string>();
            apiContracts = null; reportExporter = null;
            pauses.Clear();
        }

        private sealed class Pause
        {
            internal readonly int Id;
            internal readonly string Name, Data, Source, Watches, Stack;
            internal readonly int Line;
            internal bool Resumed;
            internal Pause(int id, string name, string data, string source, int line, string watches, string stack)
            {
                Id = id;
                Name = name;
                Data = data; Source = source; Line = line; Watches = watches; Stack = stack;
            }
        }
    }

    /// <summary>Public editor bridge. Refuses ambiguous sessions and operates only on the Unity main thread.</summary>
    public static class DevelopmentControl
    {
        private static readonly HashSet<DevelopmentSession> Sessions = new HashSet<DevelopmentSession>();
        internal static void Add(DevelopmentSession session) => Sessions.Add(session);
        internal static void Remove(DevelopmentSession session) => Sessions.Remove(session);
        private static DevelopmentSession Active()
        {
            if (!Application.isEditor || Sessions.Count != 1) throw new InvalidOperationException("Exactly one Editor game VM must be running.");
            foreach (var session in Sessions)
                if (session.Available) return session;
            throw new InvalidOperationException("Development controls are unavailable during multiplayer.");
        }
        public static bool Available
        {
            get
            {
                try { Active(); return true; }
                catch (InvalidOperationException) { return false; }
            }
        }
        public static void Reload(string module, string source) => Active().Reload(module, source);
        public static void SetBreakpoint(string name, bool enabled) => Active().SetBreakpoint(name, enabled);
        public static string[] GetBreakpoints() => Active().Breakpoints();
        public static CheckpointInfo[] GetPaused() => Active().Pauses();
        public static void SetSourceBreakpoint(string source, int line, bool enabled) => Active().SetSourceBreakpoint(source, line, enabled);
        public static (string Source, int Line)[] GetSourceBreakpoints() => Active().SourceBreakpoints();
        public static void SetWatchNames(string[] names) => Active().SetWatchNames(names);
        public static string ExportDiagnosticReport() => Active().ExportReport();
        public static string ExportLuaDefinitions() => Active().ExportDefinitions();
        public static void Resume(int id, bool nextCheckpoint = false) => Active().Resume(id, nextCheckpoint);

        public readonly struct CheckpointInfo
        {
            public readonly int Id;
            public readonly string Name, StatePreview, Source, Watches, Stack;
            public readonly int Line;
            internal CheckpointInfo(int id, string name, string encodedState, string source, int line, string watches, string stack)
            {
                Id = id;
                Name = name;
                StatePreview = encodedState; Source = source; Line = line; Watches = watches; Stack = stack;
            }
        }
    }
}
