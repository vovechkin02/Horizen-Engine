using System;
using System.Collections.Generic;
using Horizen.Lifetimes;
using MoonSharp.Interpreter;

namespace Horizen.Entities
{
    /// <summary>One Lua script instance with independent state and scope.</summary>
    internal sealed class LuaComponent
    {
        private static readonly string[] Names = { "awake", "onEnable", "start", "update", "fixedUpdate", "lateUpdate", "onDisable", "onDestroy", "onCollisionEnter", "onCollisionStay", "onCollisionExit", "onTriggerEnter", "onTriggerStay", "onTriggerExit", "onAnimationEvent", "onCollisionEnter2D", "onCollisionStay2D", "onCollisionExit2D", "onTriggerEnter2D", "onTriggerStay2D", "onTriggerExit2D" };
        private readonly Dictionary<string, DynValue> callbacks = new Dictionary<string, DynValue>();
        internal readonly DynValue Self;
        internal readonly ResourceScope Scope;
        internal readonly string Module;
        internal readonly Table Definition;
        internal bool Enabled = true;
        internal bool Awakened;
        internal bool Active;
        internal bool Started;
        internal bool Removed;

        internal LuaComponent(Script script, string module, Table definition, DynValue entity, DynValue configuration, ResourceScope scope)
        {
            Module = module;
            Definition = definition;
            Scope = scope;
            foreach (var name in Names)
            {
                var value = definition.Get(name);
                if (value.IsNil()) continue;
                if (value.Type != DataType.Function) throw new ScriptRuntimeException($"Component callback '{name}' must be a Lua function.");
                callbacks.Add(name, value);
            }
            var state = new Table(script);
            state.Set("entity", entity);
            state.Set("config", configuration);
            Self = DynValue.NewTable(state);
        }

        internal void Call(Action<ResourceScope, DynValue, DynValue[]> invoke, string name, params DynValue[] arguments)
        {
            if (Scope.HasRestrictedScopeAccess && !Scope.CanExecuteScript) return;
            if (!callbacks.TryGetValue(name, out var callback)) return;
            var values = new DynValue[arguments.Length + 1];
            values[0] = Self;
            Array.Copy(arguments, 0, values, 1, arguments.Length);
            invoke(Scope, callback, values);
        }
    }
}
