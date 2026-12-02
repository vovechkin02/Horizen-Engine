using System;
using System.Collections.Generic;
using Horizen.Assets;
using Horizen.Development;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;
using Horizen.Configuration;
using Horizen.Scripting;
using MoonSharp.Interpreter;

namespace Horizen.Core
{
    /// <summary>Owns the game entry point and enforces application lifecycle transitions.</summary>
    public sealed class GameApplication : IDisposable
    {
        private readonly IGameLog log;
        private readonly IAssetProvider provider;
        private readonly string storageRoot;
        private LuaOperation mainOperation;
        public ResourceScope Scope { get; } = new ResourceScope("game");
        private LuaRuntime runtime;
        private LuaEntryPoint entry;
        private bool mainEntered;
        private readonly List<(ResourceScope Scope, LuaOperation Job)> roleJobs = new List<(ResourceScope, LuaOperation)>();
        private bool quitRequested;
        private int exitCode;

        public GameApplication(IGameLog log, IAssetProvider provider = null, string storageRoot = null)
        {
            this.log = new DiagnosticGameLog(log ?? throw new ArgumentNullException(nameof(log)));
            this.provider = provider ?? new AddressablesAssetProvider();
            this.storageRoot = storageRoot;
        }

        public GameState State { get; private set; } = GameState.Created;
        public bool QuitRequested => quitRequested;
        public int ExitCode => exitCode;

        /// <summary>Marks the start of native initialization and entry asset loading.</summary>
        public void BeginStartup()
        {
            if (State != GameState.Created)
            {
                throw new InvalidOperationException("The game can only start once.");
            }

            State = GameState.Starting;
        }

        /// <summary>Loads and invokes the entry module after the entry asset resolves.</summary>
        public void Start(GameManifest manifest, string source, string platform, bool headless,
            IReadOnlyDictionary<string, string> sources = null)
        {
            if (State != GameState.Starting || runtime != null)
            {
                throw new InvalidOperationException("The game is not starting.");
            }

            try
            {
                manifest.Validate();
                if (manifest.deployment.requireHeadless && !headless) throw new InvalidOperationException("This game manifest requires a headless player.");
                runtime = new LuaRuntime(manifest, log, RequestQuit, Scope, provider, sources, storageRoot);
                entry = new LuaEntryPoint(runtime, source, manifest.scripts.entryPoint, manifest.scripts.entryFunction);
                runtime.Scenes.Lifecycle += (name, owner, scene) =>
                    runtime.Scheduler.RunScoped(owner, () => entry.Dispatch(name, scene));
                runtime.Network.RoleLifecycle += (owner, name, value) =>
                {
                    runtime.Scheduler.RunScoped(owner, () => entry.Dispatch(name, value));
                    var function = name == "onServerStarted" ? "serverMain" : name == "onClientStarted" ? "clientMain" : null;
                    if (function != null && !owner.IsDisposed)
                    {
                        var job = entry.StartRole(function, value, owner);
                        if (job != null) roleJobs.Add((owner, job));
                    }
                };
                var context = runtime.CreateContext(manifest, platform, headless);
                mainEntered = true;
                mainOperation = entry.Start(context, Scope);
                CheckMain();
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
        }

        /// <summary>Pumps scheduled work without running frame callbacks until main has completed.</summary>
        public void Tick(double deltaTime, double realDeltaTime)
        {
            if (runtime == null || quitRequested) return;
            try
            {
                runtime.Network.Poll();
                if (quitRequested) return;
                runtime.Behaviors.Poll();
                if (quitRequested) return;
                runtime.Cameras.Poll();
                runtime.Characters.Poll();
                if (quitRequested) return;
                runtime.Presentation.Poll();
                if (quitRequested) return;
                runtime.Scheduler.TickUpdate(deltaTime, realDeltaTime);
                CheckRoleJobs();
                CheckMain();
                // Deferred subscriptions can resolve startup dependencies without running frame or component callbacks.
                if (State == GameState.Starting && !quitRequested) runtime.Entities.Events.Dispatch();
            }
            catch (Exception exception) { Fail(exception); }
        }

        public void TickFixed()
        {
            if (runtime == null || quitRequested) return;
            try { runtime.Scheduler.TickFixed(); CheckMain(); }
            catch (Exception exception) { Fail(exception); }
        }

        private void CheckRoleJobs()
        {
            for (var i = roleJobs.Count - 1; i >= 0; i--)
            {
                var item = roleJobs[i];
                if (!item.Job.IsDone) continue;
                roleJobs.RemoveAt(i);
                if (!item.Scope.IsDisposed && item.Job.Error != null) throw new InvalidOperationException(item.Job.Error);
            }
        }

        private void CheckMain()
        {
            if (runtime.Scheduler.FatalError != null) throw new InvalidOperationException(runtime.Scheduler.FatalError);
            if (State != GameState.Starting || mainOperation == null || !mainOperation.IsDone) return;
            if (mainOperation.Error != null) throw new InvalidOperationException(mainOperation.Error);
            mainOperation = null;
            State = GameState.Running;
        }

        /// <summary>Dispatches a lifecycle event only while the game is running.</summary>
        public void Dispatch(string name, params DynValue[] arguments)
        {
            if (State != GameState.Running || quitRequested)
            {
                return;
            }

            try
            {
                if (name == "update" || name == "fixedUpdate" || name == "lateUpdate")
                {
                    runtime.Entities.Dispatch(name, arguments);
                    if (!quitRequested) runtime.States.Dispatch(name, arguments);
                    if (!quitRequested) runtime.Modes.Dispatch(name, arguments);
                }
                if (!quitRequested) entry.Dispatch(name, arguments);
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
        }

        /// <summary>Queues a quit request instead of reentering Lua from a native callback.</summary>
        public void RequestQuit(int code)
        {
            if ((State == GameState.Starting || State == GameState.Running) && !quitRequested)
            {
                quitRequested = true;
                exitCode = code;
            }
        }

        /// <summary>Reports a fatal failure and stops further gameplay callbacks.</summary>
        public void Fail(Exception exception)
        {
            if (State == GameState.Faulted || State == GameState.Stopped || State == GameState.Stopping)
            {
                return;
            }

            State = GameState.Stopping;
            var message = Describe(exception);
            log.Error(message);
            TryDispatch("onError", DynValue.NewString(message));
            Cleanup("error");
            State = GameState.Faulted;
        }

        /// <summary>Stops gameplay and invokes shutdown once if main was entered.</summary>
        public void Stop(string reason)
        {
            if (State == GameState.Stopping || State == GameState.Stopped || State == GameState.Faulted)
            {
                return;
            }

            State = GameState.Stopping;
            Cleanup(reason);
            State = GameState.Stopped;
        }

        public void Dispose() => Stop("disposed");

        private void Cleanup(string reason)
        {
            try { runtime?.BeginShutdown(); }
            catch (Exception exception) { log.Error(Describe(exception)); }
            try { runtime?.Network.EndRoleLifecycle(); }
            catch (Exception exception) { log.Error(Describe(exception)); }
            roleJobs.Clear();
            if (mainEntered)
            {
                mainEntered = false;
                TryDispatch("shutdown", DynValue.NewString(reason));
            }

            entry = null;
            mainOperation = null;
            try { runtime?.Dispose(); }
            catch (Exception exception) { log.Error(Describe(exception)); }
            finally { runtime = null; }
            try { Scope.Dispose(); }
            catch (Exception exception) { log.Error(Describe(exception)); }
        }

        private void TryDispatch(string name, params DynValue[] arguments)
        {
            try
            {
                entry?.Dispatch(name, arguments);
            }
            catch (Exception exception)
            {
                log.Error($"{name}: {Describe(exception)}");
            }
        }

        private static string Describe(Exception exception)
        {
            if (exception is InterpreterException interpreterException &&
                !string.IsNullOrEmpty(interpreterException.DecoratedMessage))
            {
                return interpreterException.DecoratedMessage;
            }

            return exception.ToString();
        }
    }
}
