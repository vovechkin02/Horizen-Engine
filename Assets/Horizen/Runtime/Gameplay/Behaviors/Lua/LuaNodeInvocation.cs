using System;
using System.Collections.Generic;
using Horizen.Gameplay.Behaviors.Tasks;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Unity.Behavior;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay.Behaviors.Lua
{
    /// <summary>Per-node coroutine lifetime. Native graph ticks only inspect completion; Lua runs on the engine scheduler.</summary>
    internal sealed class LuaNodeInvocation : IDisposable
    {
        private readonly BehaviorSignalRelay relay;
        private readonly LuaBehaviorRegistry registry;
        private readonly LuaBehaviorRegistry.Definition definition;
        private readonly Table state;
        private readonly List<BlackboardVariable> operands;
        private ResourceScope callScope;
        private LuaOperation job;
        private double deadline;
        private bool closed;
        internal bool Valid => !closed && relay != null && relay.CanExecute && registry.Resolve(definition.Key) == definition;
        internal LuaNodeInvocation(BehaviorSignalRelay relay, string key, List<BlackboardVariable> operands)
        {
            this.relay = relay;
            registry = relay?.LuaRegistry ?? throw new InvalidOperationException("No Lua behavior runtime.");
            definition = registry.Resolve(key) ?? throw new InvalidOperationException("Lua node registration expired.");
            this.operands = operands;
            state = new Table(registry.Script);
        }
        internal void Begin(int child = 0, string previous = null, string signal = null, int count = 0)
        {
            if (!Valid || job != null) throw new InvalidOperationException("Lua node invocation unavailable.");
            var script = registry.Script;
            var context = new Table(script);
            context.Set("entity", relay.EntityHandle);
            context.Set("state", DynValue.NewTable(state));
            context.Set("server", DynValue.NewBoolean(relay.ServerMode));
            context.Set("childCount", DynValue.NewNumber(count));
            context.Set("previousChild", DynValue.NewNumber(child));
            if (previous != null) context.Set("previousStatus", DynValue.NewString(previous));
            if (signal != null) context.Set("signal", DynValue.NewString(signal));
            var args = new Table(script); var index = 0;
            foreach (var pair in definition.Arguments) args.Set(pair.Key, registry.Values.Lua(operands[index++].ObjectValue, pair.Value));
            var current = relay.LuaScope.CreateChild("lua-node:" + definition.Name);
            current.IsolateScriptFailures = true;
            current.RestrictScopeAccess = true;
            deadline = registry.Scheduler.RealTime + definition.Timeout;
            current.ScriptExecutionGuard = () => Valid && registry.Scheduler.RealTime < deadline;
            callScope = current;
            // Closing the registration cancels active callbacks as well as future ones.
            try
            {
                current.Track(definition.Owner.Track(current));
                bool Allowed(CallbackArguments a) => Valid && callScope == current && !current.IsDisposed && a[0].Type == DataType.Table && a[0].Table == context;
                Bind(context, "get", 2, 2, a =>
                {
                    if (!Allowed(a)) throw new ScriptRuntimeException("Expired Lua node context.");
                    var variable = relay.GetVariable(String(a[1]));
                    return registry.Values.Lua(variable.ObjectValue, variable.Type);
                });
                Bind(context, "set", 3, 3, a =>
                {
                    if (!Allowed(a)) throw new ScriptRuntimeException("Expired Lua node context.");
                    var name = String(a[1]);
                    if (name == "Self") throw new ScriptRuntimeException("Self is read-only.");
                    var variable = relay.GetVariable(name);
                    variable.ObjectValue = registry.Values.Convert(variable.Type, a[2]);
                    return DynValue.Nil;
                });
                job = registry.Scheduler.Start(definition.Run, current, false, DynValue.NewTable(context), DynValue.NewTable(args));
            }
            catch { DisposeCall(); throw; }
        }
        internal bool Poll(out DynValue result)
        {
            result = DynValue.Nil;
            if (!Valid || job == null || callScope == null || callScope.IsDisposed || registry.Scheduler.RealTime >= deadline)
                throw new InvalidOperationException("Lua node cancelled or timed out.");
            if (!job.IsDone) return false;
            try
            {
                if (job.Error != null) throw new InvalidOperationException(job.Error);
                result = job.Result;
                return true;
            }
            finally { DisposeCall(); }
        }
        private void DisposeCall()
        {
            job?.Dispose(); job = null;
            var current = callScope; callScope = null;
            try { current?.Dispose(); }
            catch (Exception exception) { UnityEngine.Debug.LogWarning("Horizen Lua node cleanup: " + exception.Message); }
        }
        public void Dispose() { if (closed) return; closed = true; DisposeCall(); }
    }
}
