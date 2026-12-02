using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Horizen.Assets;
using Horizen.Development;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Scripting.Modules;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;

namespace Horizen.Scripting
{
    /// <summary>Registers Stage 2 APIs using explicit callbacks and opaque scope, task and asset handles.</summary>
    internal sealed class StageTwoBindings
    {
        private readonly Script script;
        private readonly ResourceScope root;
        private readonly LuaScheduler scheduler;
        private readonly AssetService assets;
        private readonly LuaModuleCache modules;
        private readonly HashSet<ResourceScope> managedScopes = new HashSet<ResourceScope>();
        private readonly ConditionalWeakTable<Table, ResourceScope> scopes = new ConditionalWeakTable<Table, ResourceScope>();

        public StageTwoBindings(Script script, ResourceScope root, LuaScheduler scheduler, AssetService assets, LuaModuleCache modules)
        {
            this.script = script;
            this.root = root;
            this.scheduler = scheduler;
            this.assets = assets;
            this.modules = modules;
        }

        public void Register()
        {
            var resources = Module("Resources");
            Bind(resources, "createScope", 1, 2, args =>
            {
                var scope = Scope(args, 1).CreateChild(String(args, 0));
                var handle = new Table(script);
                scopes.Add(handle, scope);
                return DynValue.NewTable(handle);
            });
            Bind(resources, "close", 1, 1, args =>
            {
                var scope = ResolveScope(args[0]);
                if (managedScopes.Contains(scope)) throw new ScriptRuntimeException("This scope is managed by its scene or game lifecycle.");
                RequireScopeAccess(scope);
                scope.Dispose();
                return DynValue.Nil;
            });
            Bind(resources, "isClosed", 1, 1, args => DynValue.NewBoolean(ResolveScope(args[0]).IsDisposed));

            var task = Module("Task");
            Bind(task, "start", 1, 2, args => scheduler.Token(scheduler.Start(args[0], Scope(args, 1), false)));
            Bind(task, "cancel", 1, 1, args =>
            {
                var operation = scheduler.Resolve(args[0]);
                RequireScopeAccess(operation.Owner);
                if (operation.IsDone) return DynValue.NewBoolean(false);
                operation.Dispose();
                return DynValue.NewBoolean(true);
            });
            Bind(task, "status", 1, 1, args =>
            {
                var operation = scheduler.Resolve(args[0]);
                return DynValue.NewString(!operation.IsDone ? "pending" : operation.Error == null ? "succeeded" : "failed");
            });
            Bind(task, "getError", 1, 1, args =>
            {
                var error = scheduler.Resolve(args[0]).Error;
                return error == null ? DynValue.Nil : DynValue.NewString(error);
            });
            Bind(task, "all", 1, 2, args => scheduler.Token(scheduler.Combine(Scope(args, 1), Operations(args[0]), false)));
            Bind(task, "any", 1, 2, args => scheduler.Token(scheduler.Combine(Scope(args, 1), Operations(args[0]), true)));

            var time = Module("Time");
            Bind(time, "wait", 1, 2, args => scheduler.Token(scheduler.Wait(Scope(args, 1), Number(args, 0), false)));
            Bind(time, "waitRealtime", 1, 2, args => scheduler.Token(scheduler.Wait(Scope(args, 1), Number(args, 0), true)));
            Bind(time, "nextFrame", 0, 1, args => scheduler.Token(scheduler.NextFrame(Scope(args, 0), false)));
            Bind(time, "nextFixedUpdate", 0, 1, args => scheduler.Token(scheduler.NextFrame(Scope(args, 0), true)));
            Bind(time, "getTime", 0, 0, args => DynValue.NewNumber(scheduler.GameTime));
            Bind(time, "getRealtime", 0, 0, args => DynValue.NewNumber(scheduler.RealTime));

            var asset = Module("Assets");
            Bind(asset, "load", 1, 3, args => scheduler.Token(assets.Load(String(args, 0), OptionalString(args, 1, "object"), Scope(args, 2))));
            Bind(asset, "instantiate", 1, 2, args => scheduler.Token(assets.Instantiate(String(args, 0), Scope(args, 1))));
            Bind(asset, "preload", 1, 3, args => scheduler.Token(assets.Load(String(args, 0), OptionalString(args, 1, "object"), Scope(args, 2))));
            Bind(asset, "preloadLabel", 1, 2, args => scheduler.Token(assets.PreloadLabel(String(args, 0), Scope(args, 1))));
            Bind(asset, "exists", 1, 2, args => scheduler.Token(assets.Exists(String(args, 0), Scope(args, 1))));
            Bind(asset, "getLocations", 1, 2, args => scheduler.Token(assets.Locations(String(args, 0), Scope(args, 1))));
            Bind(asset, "getDownloadSize", 1, 2, args => scheduler.Token(assets.DownloadSize(String(args, 0), Scope(args, 1))));
            Bind(asset, "downloadDependencies", 1, 2, args => scheduler.Token(assets.Download(String(args, 0), Scope(args, 1))));
            Bind(asset, "release", 1, 1, args => { assets.Resolve(args[0]).ReleaseFromScript(); return DynValue.Nil; });
            Bind(asset, "releaseInstance", 1, 1, args =>
            {
                var lease = assets.Resolve(args[0]);
                if (lease.Type != "instance") throw new ScriptRuntimeException("Expected an instantiated asset handle.");
                lease.ReleaseFromScript();
                return DynValue.Nil;
            });
            Bind(asset, "isReleased", 1, 1, args => DynValue.NewBoolean(assets.Resolve(args[0]).IsReleased));
            Bind(asset, "getText", 1, 1, args =>
            {
                var lease = assets.Resolve(args[0]);
                if (lease.Type != "text") throw new ScriptRuntimeException("Expected a text asset handle.");
                return DynValue.NewString((string)lease.Value);
            });

            Module("Modules");
            var native = Module("__horizen_native");
            Bind(native, "checkOperation", 1, 1, args => { scheduler.Resolve(args[0]); return DynValue.Nil; });
            Bind(native, "moduleRevision", 1, 1, args => DynValue.NewNumber(modules.Revision(String(args, 0))));
            Bind(native, "compileModule", 1, 1, args => modules.Compile(script, String(args, 0)));
            Bind(native, "loadModule", 1, 2, args =>
            {
                var address = modules.Address(String(args, 0));
                var scope = Scope(args, 1);
                return scheduler.Token(modules.Contains(address)
                    ? scheduler.CreateOperation(scope, operation => operation.Complete(DynValue.NewString(address)))
                    : assets.Source(address, scope, source => modules.Store(address, source)));
            });
            // Private coroutine.yield capability, no raw coroutine library or unrestricted file loader.
            script.DoString(LuaPrelude.Source, null, "Horizen/runtime-prelude");
            ApiContracts.Record(script.Globals, "await", 1, 1, false);
            ApiContracts.Record(script.Globals, "require", 1, 1, false);
            ApiContracts.Record(script.Globals.Get("Modules").Table, "load", 1, 2, false);
            ApiContracts.Record(script.Globals.Get("Modules").Table, "follow", 2, 2, false);
        }

        private Table Module(string name)
        {
            var table = new Table(script);
            script.Globals.Set(name, DynValue.NewTable(table));
            return table;
        }

        private static void Bind(Table table, string name, int minimum, int maximum, Func<CallbackArguments, DynValue> function)
            => LuaValues.Bind(table, name, minimum, maximum, function);

        internal ResourceScope Scope(CallbackArguments arguments, int index)
        {
            var scope = index >= arguments.Count || arguments[index].IsNil() ? (scheduler.CurrentScope ?? root) : ResolveScope(arguments[index]);
            ExecutionPolicy.RequireAllocation(scope);
            return scope;
        }

        /// <summary>Prevents isolated callbacks from escaping their lifetime through explicitly supplied scopes.</summary>
        private void RequireScopeAccess(ResourceScope scope)
        {
            ExecutionPolicy.RequireOwnership(scope);
        }

        /// <summary>Exposes a lifecycle-owned scope without allowing Lua to close it directly.</summary>
        internal DynValue ManagedScope(ResourceScope scope)
        {
            managedScopes.RemoveWhere(item => item.IsDisposed);
            managedScopes.Add(scope);
            var handle = new Table(script);
            scopes.Add(handle, scope);
            return DynValue.NewTable(handle);
        }

        private ResourceScope ResolveScope(DynValue value)
        {
            if (value.Type != DataType.Table || !scopes.TryGetValue(value.Table, out var scope))
                throw new ScriptRuntimeException("Expected a resource scope handle.");
            return scope;
        }

        private static string String(CallbackArguments arguments, int index)
        {
            var value = arguments[index];
            if (value.Type != DataType.String || string.IsNullOrWhiteSpace(value.String) || value.String != value.String.Trim())
                throw new ScriptRuntimeException("Expected a nonempty string without surrounding whitespace.");
            return value.String;
        }

        private static string OptionalString(CallbackArguments arguments, int index, string fallback)
            => index >= arguments.Count || arguments[index].IsNil() ? fallback : String(arguments, index);

        private static double Number(CallbackArguments arguments, int index)
        {
            if (arguments[index].Type != DataType.Number) throw new ScriptRuntimeException("Expected a number.");
            return arguments[index].Number;
        }

        private IReadOnlyList<LuaOperation> Operations(DynValue value)
        {
            if (value.Type != DataType.Table) throw new ScriptRuntimeException("Expected an array of operations.");
            var operations = new List<LuaOperation>();
            foreach (var pair in value.Table.Pairs)
            {
                if (pair.Key.Type != DataType.Number || pair.Key.Number < 1 || pair.Key.Number > 1024 || Math.Truncate(pair.Key.Number) != pair.Key.Number)
                    throw new ScriptRuntimeException("Expected a dense array of up to 1024 operations.");
                operations.Add(null);
            }
            for (var i = 0; i < operations.Count; i++) operations[i] = scheduler.Resolve(value.Table.Get(i + 1));
            return operations;
        }
    }
}
