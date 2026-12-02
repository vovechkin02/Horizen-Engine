using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Unity.Behavior;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay.Behaviors.Lua
{
    /// <summary>VM-owned registry of explicitly declared native Lua node adapters.</summary>
    internal sealed class LuaBehaviorRegistry
    {
        internal sealed class Definition : IDisposable
        {
            internal string Name, Key, Kind;
            internal DynValue Run;
            internal Dictionary<string, Type> Arguments;
            internal double Timeout;
            internal ResourceScope Owner;
            internal ResourceScope.Registration Registration;
            internal bool Closed;
            internal System.Action Remove;
            public void Dispose()
            {
                if (Closed) return;
                Closed = true;
                Registration?.Dispose();
                Remove?.Invoke();
            }
        }
        private readonly Dictionary<string, Definition> names = new Dictionary<string, Definition>(StringComparer.Ordinal);
        private readonly Dictionary<string, Definition> keys = new Dictionary<string, Definition>(StringComparer.Ordinal);
        private long next;
        internal readonly Script Script;
        internal readonly LuaScheduler Scheduler;
        internal readonly BehaviorValues Values;
        internal LuaBehaviorRegistry(Script script, LuaScheduler scheduler, BehaviorValues values)
        { Script = script; Scheduler = scheduler; Values = values; }
        internal IEnumerable<string> Names => names.Keys;
        internal bool TryGet(string name, out Definition definition) => names.TryGetValue(name, out definition);
        internal Definition Resolve(string key) => keys.TryGetValue(key, out var value) && !value.Closed && !value.Owner.IsDisposed ? value : null;
        internal DynValue Register(string kind, string name, Table config, ResourceScope owner)
        {
            if (!name.StartsWith("Lua/", StringComparison.Ordinal) || name.Length > 96 || name.Length == 4 || name.Any(c => !(char.IsLetterOrDigit(c) || c == '/' || c == '_' || c == '-')) || names.ContainsKey(name) || names.Count >= 128)
                throw new ScriptRuntimeException("Expected a unique Lua/ node name (maximum 128 registrations).");
            BehaviorCompiler.Keys(config, "args", "run", "timeout");
            var run = config.Get("run");
            if (run.Type != DataType.Function) throw new ScriptRuntimeException("A Lua run function is required.");
            var timeout = config.Get("timeout").IsNil() ? 30 : Number(config.Get("timeout"));
            if (timeout < 0.1 || timeout > 60) throw new ScriptRuntimeException("Callback timeout must be 0.1–60 seconds.");
            var arguments = new Dictionary<string, Type>(StringComparer.Ordinal);
            if (!config.Get("args").IsNil())
            {
                var table = Table(config.Get("args"));
                if (table.MetaTable != null) throw new ScriptRuntimeException("Expected plain argument declarations.");
                foreach (var pair in table.Pairs)
                {
                    if (arguments.Count >= 32) throw new ScriptRuntimeException("Too many node arguments.");
                    arguments.Add(String(pair.Key), BehaviorValues.TypeFor(String(pair.Value)));
                }
            }
            var definition = new Definition { Name = name, Key = name + "#" + checked(++next), Kind = kind, Run = run, Arguments = arguments, Timeout = timeout, Owner = owner };
            definition.Remove = () => { names.Remove(name); keys.Remove(definition.Key); };
            definition.Registration = owner.Track(definition);
            names.Add(name, definition); keys.Add(definition.Key, definition);
            return DynValue.True;
        }
        internal bool Unregister(string name)
        {
            if (!names.TryGetValue(name, out var definition)) return false;
            ExecutionPolicy.RequireOwnership(definition.Owner);
            definition.Dispose(); return true;
        }
        internal DynValue Describe(Definition definition)
        {
            var result = new Table(Script); var args = new Table(Script);
            foreach (var pair in definition.Arguments) args.Set(pair.Key, DynValue.NewString(BehaviorValues.Name(pair.Value)));
            result.Set("kind", DynValue.NewString(definition.Kind)); result.Set("args", DynValue.NewTable(args));
            return DynValue.NewTable(result);
        }
    }
}
