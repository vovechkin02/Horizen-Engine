using System;
using System.Collections.Generic;
using Horizen.Core;
using Horizen.Events;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay
{
    /// <summary>One exclusive state or mode channel with registered Lua definitions and scoped instances.</summary>
    public sealed class GameFlow : IDisposable
    {
        private readonly Script script;
        private readonly LuaScheduler scheduler;
        private readonly ResourceScope root;
        private readonly LuaEventBus events;
        private readonly IGameLog log;
        private readonly Action<ResourceScope, DynValue, DynValue[]> invoke;
        private readonly Func<ResourceScope, DynValue> scopeHandle;
        private readonly Dictionary<string, Definition> definitions = new Dictionary<string, Definition>(StringComparer.Ordinal);
        private readonly bool mode;
        private readonly string prefix;
        private Instance current;
        private bool busy;
        private bool disposed;

        internal GameFlow(Script script, LuaScheduler scheduler, ResourceScope root, LuaEventBus events,
            IGameLog log, Action<ResourceScope, DynValue, DynValue[]> invoke, Func<ResourceScope, DynValue> scopeHandle, bool mode)
        {
            this.script = script;
            this.scheduler = scheduler;
            this.root = root;
            this.events = events;
            this.log = log;
            this.invoke = invoke;
            this.scopeHandle = scopeHandle;
            this.mode = mode;
            prefix = mode ? "mode" : "state";
        }

        internal void Register()
        {
            var module = new Table(script);
            script.Globals.Set(mode ? "GameModes" : "GameStates", DynValue.NewTable(module));
            Bind(module, "register", 2, 2, args =>
            {
                var name = String(args[0]);
                if (definitions.Count >= 256 || definitions.ContainsKey(name)) throw new ScriptRuntimeException("Duplicate or excessive game definitions.");
                definitions.Add(name, new Definition(name, Table(args[1]), mode));
                return DynValue.Nil;
            });
            Bind(module, "unregister", 1, 1, args =>
            {
                var name = String(args[0]);
                if (busy || current?.Definition.Name == name) throw new ScriptRuntimeException("Cannot unregister an active or transitioning definition.");
                return DynValue.NewBoolean(definitions.Remove(name));
            });
            Bind(module, "getAll", 0, 0, args =>
            {
                var list = new Table(script);
                var names = new List<string>(definitions.Keys);
                names.Sort(StringComparer.Ordinal);
                for (var i = 0; i < names.Count; i++) list.Set(i + 1, DynValue.NewString(names[i]));
                return DynValue.NewTable(list);
            });
            Bind(module, mode ? "start" : "set", 1, 2, args =>
            {
                if (!definitions.TryGetValue(String(args[0]), out var definition)) throw new ScriptRuntimeException("Unknown " + prefix + ".");
                return scheduler.Token(Transition(definition, args.Count == 2 ? args[1] : DynValue.Nil));
            });
            Bind(module, mode ? "finish" : "clear", 0, 1, args => scheduler.Token(Transition(null, args.Count == 1 ? args[0] : DynValue.Nil)));
            Bind(module, "getCurrent", 0, 0, args => current == null ? DynValue.Nil : DynValue.NewString(current.Definition.Name));
            Bind(module, "getState", 0, 0, args => current?.Self ?? DynValue.Nil);
            Bind(module, "isPaused", 0, 0, args => DynValue.NewBoolean(current?.Paused ?? false));
            Bind(module, "pause", 0, 0, args => scheduler.Token(Pause(true)));
            Bind(module, "resume", 0, 0, args => scheduler.Token(Pause(false)));
            Bind(module, "dispatch", 1, 2, args =>
            {
                // Queue a named gameplay event, not an arbitrary lifecycle invocation.
                var name = String(args[0]);
                var value = args.Count == 2 ? args[1] : DynValue.Nil;
                var target = current ?? throw new ScriptRuntimeException("No active " + prefix + ".");
                return scheduler.Token(scheduler.CreateOperation(target.Scope, operation =>
                {
                    if (current != target) throw new InvalidOperationException("Game definition changed.");
                    Call(target, "onEvent", DynValue.NewString(name), value);
                    operation.Complete(DynValue.Nil);
                }));
            });
        }

        private LuaOperation Transition(Definition definition, DynValue data)
        {
            return Enqueue(operation =>
            {
                End(definition == null ? data : DynValue.NewString("replaced"));
                if (definition == null) { operation.Complete(DynValue.Nil); return; }
                var scope = root.CreateChild(prefix + ":" + definition.Name);
                var self = new Table(script);
                self.Set("name", DynValue.NewString(definition.Name));
                self.Set("scope", scopeHandle(scope));
                self.Set("config", data);
                var next = new Instance(definition, scope, DynValue.NewTable(self));
                current = next;
                try
                {
                    Call(next, "initialize", data);
                    Call(next, mode ? "start" : "enter", data);
                    events.Emit("global:" + prefix + ".entered", next.Self);
                    operation.Complete(next.Self);
                }
                catch
                {
                    current = null;
                    try { Call(next, "dispose"); }
                    catch (Exception exception) { log.Error(exception.ToString()); }
                    finally { Close(scope); }
                    throw;
                }
            });
        }

        private LuaOperation Pause(bool paused)
        {
            return Enqueue(operation =>
            {
                var instance = current ?? throw new InvalidOperationException("No active " + prefix + ".");
                if (instance.Paused != paused)
                {
                    Call(instance, paused ? "pause" : "resume");
                    instance.Paused = paused;
                }
                operation.Complete(DynValue.Nil);
            });
        }

        private LuaOperation Enqueue(Action<LuaOperation> action)
        {
            if (disposed || busy) throw new ScriptRuntimeException("Game transition already pending or service closed.");
            busy = true;
            try { return scheduler.CreateOperation(root, action, () => busy = false); }
            catch { busy = false; throw; }
        }

        private void End(DynValue reason)
        {
            var old = current;
            if (old == null) return;
            current = null;
            try { Call(old, mode ? "finish" : "exit", reason); }
            finally
            {
                try { Call(old, "dispose"); }
                finally { Close(old.Scope); }
            }
            events.Emit("global:" + prefix + ".exited", old.Self);
        }

        internal void Dispatch(string phase, DynValue[] arguments)
        {
            var instance = current;
            if (instance != null && !instance.Paused) Call(instance, phase, arguments);
        }

        private void Call(Instance instance, string name, params DynValue[] arguments)
        {
            if (!instance.Definition.Callbacks.TryGetValue(name, out var callback)) return;
            var values = new DynValue[arguments.Length + 1];
            values[0] = instance.Self;
            Array.Copy(arguments, 0, values, 1, arguments.Length);
            invoke(instance.Scope, callback, values);
        }

        private void Close(ResourceScope scope)
        {
            try { scope.Dispose(); }
            catch (Exception exception) { log.Error(exception.ToString()); }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { End(DynValue.NewString("shutdown")); }
            catch (Exception exception) { log.Error(exception.ToString()); }
            definitions.Clear();
        }

        private sealed class Definition
        {
            internal readonly string Name;
            internal readonly Dictionary<string, DynValue> Callbacks = new Dictionary<string, DynValue>(StringComparer.Ordinal);
            internal Definition(string name, Table table, bool mode)
            {
                Name = name;
                foreach (var key in new[] { "initialize", mode ? "start" : "enter", mode ? "finish" : "exit",
                    "update", "fixedUpdate", "lateUpdate", "pause", "resume", "onEvent", "dispose" })
                {
                    var value = table.Get(key);
                    if (value.IsNil()) continue;
                    if (value.Type != DataType.Function) throw new ScriptRuntimeException("Invalid callback: " + key);
                    Callbacks.Add(key, value);
                }
            }
        }

        private sealed class Instance
        {
            internal readonly Definition Definition;
            internal readonly ResourceScope Scope;
            internal readonly DynValue Self;
            internal bool Paused;
            internal Instance(Definition definition, ResourceScope scope, DynValue self)
            {
                Definition = definition;
                Scope = scope;
                Self = self;
            }
        }
    }
}
