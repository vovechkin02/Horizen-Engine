using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Presentation;
using Horizen.Persistence;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using UnityEngine;
using UnityEngine.Profiling;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Development
{
    /// <summary>Bounded VM diagnostics and explicitly timed script operations without exposing an evaluator.</summary>
    internal sealed class DiagnosticsService
    {
        private readonly Script script;
        private readonly LuaScheduler scheduler;
        private readonly EntityService entities;
        private readonly ResourceScope root;
        private readonly DiagnosticGameLog log;
        private DynValue apiSnapshot;
        private DynValue contractSnapshot;
        internal DynValue ContractSnapshot => contractSnapshot;
        private readonly Dictionary<string, Timing> timings = new Dictionary<string, Timing>(StringComparer.Ordinal);
        private readonly Dictionary<Table, Span> active = new Dictionary<Table, Span>();
        internal DiagnosticsService(Script script, LuaScheduler scheduler, EntityService entities, ResourceScope root, DiagnosticGameLog log)
        { this.script = script; this.scheduler = scheduler; this.entities = entities; this.root = root; this.log = log; }

        internal void Register()
        {
            var table = new Table(script); script.Globals.Set("Diagnostics", DynValue.NewTable(table));
            Bind(table, "getStats", 0, 0, a => Stats());
            Bind(table, "getReport", 0, 0, a => Report());
            Bind(table, "getApi", 0, 0, a => LuaDataCodec.Copy(script, apiSnapshot));
            Bind(table, "getApiContracts", 0, 1, a =>
                LuaDataCodec.Copy(script, a.Count == 0 ? contractSnapshot : contractSnapshot.Table.Get(String(a[0]))));
            Bind(table, "describeHandle", 1, 1, a => DescribeMembers(Table(a[0])));
            Bind(table, "getLogs", 0, 0, a => Logs());
            Bind(table, "clearLogs", 0, 0, a => { log.Clear(); return DynValue.True; });
            Bind(table, "begin", 1, 1, a => Begin(String(a[0])));
            Bind(table, "finish", 1, 1, a => Finish(a[0]));
            Bind(table, "getTimings", 0, 0, a => GetTimings());
            Bind(table, "resetTimings", 0, 0, a => { if (active.Count != 0) throw new ScriptRuntimeException("Finish active spans first."); timings.Clear(); return DynValue.True; });
            Bind(table, "getScope", 0, 0, a => DynValue.NewString(scheduler.CurrentScope?.Name ?? "game"));
            apiSnapshot = Api();
            contractSnapshot = Contracts();
        }
        private DynValue Stats()
        {
            var table = new Table(script);
            table.Set("frame", DynValue.NewNumber(scheduler.Frame)); table.Set("fixedFrame", DynValue.NewNumber(scheduler.FixedFrame));
            table.Set("gameTime", DynValue.NewNumber(scheduler.GameTime)); table.Set("realTime", DynValue.NewNumber(scheduler.RealTime));
            table.Set("pendingOperations", DynValue.NewNumber(scheduler.PendingCount)); table.Set("entities", DynValue.NewNumber(entities.LiveCount));
            table.Set("retainedNativeAssets", DynValue.NewNumber(Horizen.Assets.NativeSessionAssets.Count));
            table.Set("activeOperations", DynValue.NewNumber(scheduler.ActiveOperationCount));
            table.Set("activeTasks", DynValue.NewNumber(scheduler.ActiveJobCount));
            table.Set("eventSubscriptions", DynValue.NewNumber(entities.Events.SubscriptionCount));
            table.Set("queuedEvents", DynValue.NewNumber(entities.Events.QueuedCount));
            table.Set("allocatedBytes", DynValue.NewNumber(Profiler.GetTotalAllocatedMemoryLong()));
            table.Set("reservedBytes", DynValue.NewNumber(Profiler.GetTotalReservedMemoryLong()));
            table.Set("managedBytes", DynValue.NewNumber(GC.GetTotalMemory(false)));
            table.Set("developmentBuild", DynValue.NewBoolean(UnityEngine.Debug.isDebugBuild));
            table.Set("editor", DynValue.NewBoolean(Application.isEditor));
            table.Set("activeTimings", DynValue.NewNumber(active.Count));
            return DynValue.NewTable(table);
        }
        /// <summary>Returns a detached diagnostic summary without logs, checkpoint data or game secrets.</summary>
        private DynValue Report()
        {
            var report = new Table(script);
            report.Set("schema", DynValue.NewNumber(1));
            report.Set("engineVersion", DynValue.NewString(Horizen.Configuration.GameManifest.EngineVersion));
            report.Set("stats", Stats());
            report.Set("logCounts", DynValue.NewTable(LogCounts()));
            return DynValue.NewTable(report);
        }

        private Table LogCounts()
        {
            var table = new Table(script);
            foreach (var level in new[] { "info", "warning", "error" }) table.Set(level, DynValue.NewNumber(log.Entries.Count(entry => entry.Level == level)));
            return table;
        }

        internal string ExportReport()
        {
            var report = new ReportData
            {
                schema = 1,
                engineVersion = Horizen.Configuration.GameManifest.EngineVersion,
                metrics = Stats().Table.Pairs.OrderBy(pair => pair.Key.String, StringComparer.Ordinal).Select(pair => new Metric
                {
                    name = pair.Key.String,
                    value = pair.Value.Type == DataType.Boolean ? (pair.Value.Boolean ? 1 : 0) : pair.Value.Number,
                    isBoolean = pair.Value.Type == DataType.Boolean
                }).ToArray(),
                logCounts = LogCounts().Pairs.Select(pair => new Metric { name = pair.Key.String, value = pair.Value.Number }).ToArray()
            };
            return JsonUtility.ToJson(report, true);
        }

        [Serializable] private sealed class ReportData
        {
            public int schema;
            public string engineVersion;
            public Metric[] metrics, logCounts;
        }

        [Serializable] private sealed class Metric
        {
            public string name;
            public double value;
            public bool isBoolean;
        }

        private DynValue Api()
        {
            var result = new Table(script);
            foreach (var pair in script.Globals.Pairs)
            {
                if (pair.Key.Type != DataType.String || pair.Value.Type != DataType.Table || string.IsNullOrEmpty(pair.Key.String) || !char.IsUpper(pair.Key.String[0])) continue;
                var names = new List<string>();
                Collect(pair.Value.Table, "", 0, new HashSet<Table>(), names);
                var members = new Table(script); var index = 0;
                foreach (var name in names.OrderBy(x => x, StringComparer.Ordinal)) members.Set(++index, DynValue.NewString(name));
                result.Set(pair.Key.String, DynValue.NewTable(members));
            }
            return DynValue.NewTable(result);
        }

        private static void Collect(Table module, string prefix, int depth, HashSet<Table> path, List<string> names)
        {
            if (depth > 3 || !path.Add(module)) return;
            foreach (var member in module.Pairs)
            {
                if (names.Count >= 512) break;
                if (member.Key.Type != DataType.String) continue;
                var name = prefix + member.Key.String;
                if (member.Value.Type == DataType.Function || member.Value.Type == DataType.ClrFunction) names.Add(name);
                else if (member.Value.Type == DataType.Table) Collect(member.Value.Table, name + ".", depth + 1, path, names);
            }
            path.Remove(module);
        }

        /// <summary>Snapshots engine modules at registration and inspects tables without invoking methods.</summary>
        private DynValue Contracts()
        {
            var result = new Table(script);
            foreach (var pair in script.Globals.Pairs)
            {
                if (pair.Key.Type != DataType.String) continue;
                var name = pair.Key.String;
                if (pair.Value.Type == DataType.Table && !string.IsNullOrEmpty(name) && char.IsUpper(name[0]))
                    result.Set(name, DescribeMembers(pair.Value.Table));
            }
            var globals = new Table(script);
            foreach (var name in new[] { "await", "require" })
            {
                var row = new Table(script);
                ApiContracts.Describe(script.Globals, name, script.Globals.Get(name), row);
                globals.Set(name, DynValue.NewTable(row));
            }
            result.Set("globals", DynValue.NewTable(globals));
            return DynValue.NewTable(result);
        }

        private DynValue DescribeMembers(Table owner)
        {
            var members = new Table(script);
            var visited = new HashSet<Table>();
            var count = 0;
            var scanned = 0;
            void Visit(Table table, string prefix, int depth)
            {
                if (depth > 3 || !visited.Add(table)) return;
                foreach (var member in table.Pairs)
                {
                    if (++scanned > 4096 || count >= 512) break;
                    if (member.Key.Type != DataType.String || member.Key.String.Length > 128) continue;
                    var name = prefix + member.Key.String;
                    if (name.Length > 512) continue;
                    if (member.Value.Type == DataType.ClrFunction || member.Value.Type == DataType.Function)
                    {
                        var row = new Table(script);
                        ApiContracts.Describe(table, member.Key.String, member.Value, row);
                        members.Set(name, DynValue.NewTable(row));
                        count++;
                    }
                    else if (member.Value.Type == DataType.Table) Visit(member.Value.Table, name + ".", depth + 1);
                }
                visited.Remove(table);
            }
            Visit(owner, "", 0);
            return DynValue.NewTable(members);
        }

        private DynValue Logs()
        {
            var list = new Table(script); var index = 0;
            foreach (var entry in log.Entries)
            {
                var row = new Table(script);
                row.Set("level", DynValue.NewString(entry.Level)); row.Set("message", DynValue.NewString(entry.Message)); row.Set("timestamp", DynValue.NewString(entry.Timestamp));
                list.Set(++index, DynValue.NewTable(row));
            }
            return DynValue.NewTable(list);
        }

        private DynValue Begin(string name)
        {
            if (active.Count >= 128 || (!timings.ContainsKey(name) && timings.Count >= 128)) throw new ScriptRuntimeException("Timing capacity exceeded.");
            if (!timings.TryGetValue(name, out var timing)) timings.Add(name, timing = new Timing());
            var token = new Table(script); var span = new Span(name, Stopwatch.GetTimestamp());
            active.Add(token, span);
            try { span.Registration = (scheduler.CurrentScope ?? root).Track(new PresentationResources.Cleanup(() => active.Remove(token))); }
            catch { active.Remove(token); throw; }
            return DynValue.NewTable(token);
        }
        private DynValue Finish(DynValue token)
        {
            if (token.Type != DataType.Table || !active.TryGetValue(token.Table, out var span)) throw new ScriptRuntimeException("Expected a live timing token.");
            active.Remove(token.Table); span.Registration?.Dispose();
            var ms = (Stopwatch.GetTimestamp() - span.Start) * 1000d / Stopwatch.Frequency;
            var timing = timings[span.Name]; timing.Count++; timing.Total += ms; timing.Max = Math.Max(timing.Max, ms);
            return DynValue.NewNumber(ms);
        }
        private DynValue GetTimings()
        {
            var table = new Table(script);
            foreach (var pair in timings.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                var row = new Table(script); var timing = pair.Value;
                row.Set("count", DynValue.NewNumber(timing.Count)); row.Set("totalMs", DynValue.NewNumber(timing.Total));
                row.Set("maximumMs", DynValue.NewNumber(timing.Max)); row.Set("meanMs", DynValue.NewNumber(timing.Count == 0 ? 0 : timing.Total / timing.Count));
                table.Set(pair.Key, DynValue.NewTable(row));
            }
            return DynValue.NewTable(table);
        }
        private sealed class Timing { internal long Count; internal double Total, Max; }
        private sealed class Span
        {
            internal readonly string Name; internal readonly long Start;
            internal ResourceScope.Registration Registration;
            internal Span(string name, long start) { Name = name; Start = start; }
        }
    }
}
