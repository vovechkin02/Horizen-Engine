using System;
using System.Collections.Generic;
using Horizen.Gameplay.Behaviors.Tasks;
using MoonSharp.Interpreter;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.Scripting;
using Status = Unity.Behavior.Node.Status;

namespace Horizen.Gameplay.Behaviors.Lua
{
    /// <summary>Shared result contract for native Lua action, condition and event nodes.</summary>
    internal static class LuaNodeResult
    {
        internal static Status Parse(DynValue value)
        {
            if (value.Type == DataType.Boolean) return value.Boolean ? Status.Success : Status.Failure;
            if (value.Type == DataType.String)
                switch (value.String) { case "success": return Status.Success; case "failure": return Status.Failure; case "running": return Status.Running; }
            throw new InvalidOperationException("Expected success, failure, running or boolean.");
        }
    }

    [Serializable, Preserve]
    public sealed class LuaActionNode : Unity.Behavior.Action
    {
        public string Key, Kind, EventName;
        [SerializeReference] public List<BlackboardVariable> Arguments = new List<BlackboardVariable>();
        [NonSerialized] private LuaNodeInvocation invocation;
        [NonSerialized] private bool waiting, hasEvent;
        [NonSerialized] private string eventPayload;
        protected override Status OnStart()
        {
            try { invocation = new LuaNodeInvocation(BehaviorSignalRelay.Resolve(GameObject), Key, Arguments); waiting = false; hasEvent = false; eventPayload = null; return Step(); }
            catch (Exception exception) { Debug.LogWarning("Horizen Lua node: " + exception.Message); return Status.Failure; }
        }
        protected override Status OnUpdate()
        {
            try { return Step(); }
            catch (Exception exception) { Debug.LogWarning("Horizen Lua node: " + exception.Message); return Status.Failure; }
        }
        private Status Step()
        {
            if (invocation == null || !invocation.Valid) return Status.Failure;
            if (!waiting)
            {
                if (Kind == "event" && !hasEvent)
                {
                    if (!BehaviorSignalRelay.Resolve(GameObject).Receive(EventName, out eventPayload)) return Status.Running;
                    hasEvent = true;
                }
                invocation.Begin(signal: eventPayload); waiting = true; return Status.Running;
            }
            if (!invocation.Poll(out var value)) return Status.Running;
            waiting = false;
            if (Kind == "condition") return value.Type == DataType.Boolean && value.Boolean ? Status.Success : Status.Failure;
            return LuaNodeResult.Parse(value);
        }
        protected override void OnEnd() { invocation?.Dispose(); invocation = null; waiting = false; hasEvent = false; eventPayload = null; }
    }

    /// <summary>Lua guard followed by native child execution.</summary>
    [Serializable, Preserve]
    public sealed class LuaModifierNode : Modifier
    {
        public string Key;
        [SerializeReference] public List<BlackboardVariable> Arguments = new List<BlackboardVariable>();
        [NonSerialized] private LuaNodeInvocation invocation;
        [NonSerialized] private bool childStarted;
        protected override Status OnStart()
        {
            try
            {
                childStarted = false;
                invocation = new LuaNodeInvocation(BehaviorSignalRelay.Resolve(GameObject), Key, Arguments);
                invocation.Begin(); return Status.Running;
            }
            catch (Exception exception) { Debug.LogWarning("Horizen Lua modifier: " + exception.Message); return Status.Failure; }
        }
        protected override Status OnUpdate()
        {
            try
            {
                if (!invocation.Valid) return Status.Failure;
                if (childStarted) return Child.CurrentStatus == Status.Running || Child.CurrentStatus == Status.Waiting ? Status.Running : Child.CurrentStatus;
                if (!invocation.Poll(out var result)) return Status.Running;
                if (result.Type != DataType.Boolean || !result.Boolean) return Status.Failure;
                childStarted = true;
                var status = StartNode(Child);
                return status == Status.Waiting ? Status.Running : status;
            }
            catch (Exception exception) { Debug.LogWarning("Horizen Lua modifier: " + exception.Message); return Status.Failure; }
        }
        protected override void OnEnd() { invocation?.Dispose(); invocation = null; }
    }

    /// <summary>Lua chooses one native child at a time and receives the previous child's terminal status.</summary>
    [Serializable, Preserve]
    public sealed class LuaCompositeNode : Composite
    {
        public string Key;
        [SerializeReference] public List<BlackboardVariable> Arguments = new List<BlackboardVariable>();
        [NonSerialized] private LuaNodeInvocation invocation;
        [NonSerialized] private int active;
        protected override Status OnStart()
        {
            try
            {
                active = -1;
                invocation = new LuaNodeInvocation(BehaviorSignalRelay.Resolve(GameObject), Key, Arguments);
                invocation.Begin(count: Children.Count); return Status.Running;
            }
            catch (Exception exception) { Debug.LogWarning("Horizen Lua composite: " + exception.Message); return Status.Failure; }
        }
        protected override Status OnUpdate()
        {
            try
            {
                if (!invocation.Valid) return Status.Failure;
                if (active >= 0)
                {
                    var status = Children[active].CurrentStatus;
                    if (status == Status.Running || status == Status.Waiting) return Status.Running;
                    invocation.Begin(active + 1, status.ToString(), count: Children.Count); active = -1; return Status.Running;
                }
                if (!invocation.Poll(out var result)) return Status.Running;
                if (result.Type != DataType.Number)
                {
                    var status = LuaNodeResult.Parse(result);
                    if (status == Status.Running) invocation.Begin(count: Children.Count);
                    return status;
                }
                active = BehaviorValues.Integer(result, 1, Children.Count) - 1;
                StartNode(Children[active]); return Status.Running;
            }
            catch (Exception exception) { Debug.LogWarning("Horizen Lua composite: " + exception.Message); return Status.Failure; }
        }
        protected override void OnEnd() { invocation?.Dispose(); invocation = null; active = -1; }
    }
}
