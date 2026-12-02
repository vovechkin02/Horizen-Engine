using System;
using System.Collections.Generic;
using MoonSharp.Interpreter;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;

namespace Horizen.Scripting
{
    /// <summary>Validates an entry module and caches its application callbacks.</summary>
    public sealed class LuaEntryPoint
    {
        private static readonly string[] CallbackNames =
        {
            "update", "fixedUpdate", "lateUpdate", "onPause", "onResume", "onFocusChanged",
            "onLowMemory", "onError", "shutdown",
            "onSceneLoading", "onSceneLoaded", "onSceneActivated", "onSceneUnloading", "onSceneUnloaded",
            "onServerStarted", "onServerStopped", "onClientStarted", "onClientStopped",
            "onClientConnected", "onClientDisconnected", "onNetworkTick", "onSessionJoined", "onSessionLeft", "serverMain", "clientMain"
        };

        private readonly LuaRuntime runtime;
        private readonly Dictionary<string, DynValue> callbacks = new Dictionary<string, DynValue>(StringComparer.Ordinal);
        private readonly DynValue main;

        public LuaEntryPoint(LuaRuntime runtime, string source, string sourceName, string entryFunction)
        {
            this.runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            var module = runtime.Execute(source, sourceName);
            if (module.Type != DataType.Table)
            {
                throw new ScriptRuntimeException("The entry script must return a game module table.");
            }

            main = module.Table.Get(entryFunction);
            if (main.Type != DataType.Function)
            {
                throw new ScriptRuntimeException($"Missing Lua entry function '{entryFunction}'.");
            }

            foreach (var name in CallbackNames)
            {
                var callback = module.Table.Get(name);
                if (callback.IsNil())
                {
                    continue;
                }

                if (callback.Type != DataType.Function)
                {
                    throw new ScriptRuntimeException($"Lifecycle callback '{name}' must be a Lua function.");
                }

                callbacks.Add(name, callback);
            }
        }

        /// <summary>Invokes the required entry function.</summary>
        public LuaOperation Start(DynValue context, ResourceScope scope) => runtime.Scheduler.Start(main, scope, true, context);

        /// <summary>Schedules optional asynchronous role entry functions within their session role scopes.</summary>
        internal LuaOperation StartRole(string name, DynValue context, ResourceScope scope)
        {
            return callbacks.TryGetValue(name, out var callback) ? runtime.Scheduler.Start(callback, scope, false, context) : null;
        }

        /// <summary>Invokes an optional callback if it was declared at module load.</summary>
        public void Dispatch(string name, params DynValue[] arguments)
        {
            if (callbacks.TryGetValue(name, out var callback))
            {
                runtime.Invoke(callback, arguments);
            }
        }
    }
}
