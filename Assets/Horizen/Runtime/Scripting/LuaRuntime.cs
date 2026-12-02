using System;
using System.Threading;
using System.Collections.Generic;
using Horizen.Assets;
using Horizen.Networking;
using Horizen.Entities;
using Horizen.Characters;
using Horizen.Scenes;
using Horizen.Gameplay;
using Horizen.Gameplay.Cameras;
using Horizen.Gameplay.Inputs;
using Horizen.Gameplay.Physics;
using Horizen.Gameplay.Animation;
using Horizen.Gameplay.Behaviors;
using Horizen.Presentation;
using Horizen.Persistence;
using Horizen.Localization;
using Horizen.Development;
using Horizen.Lifetimes;
using Horizen.Scripting.Modules;
using Horizen.Scripting.Scheduling;
using Horizen.Configuration;
using Horizen.Core;
using MoonSharp.Interpreter;

namespace Horizen.Scripting
{
    /// <summary>Owns one game VM and invokes bounded callbacks and scheduled coroutine tasks.</summary>
    public sealed class LuaRuntime : IDisposable
    {
        private readonly int ownerThreadId = Thread.CurrentThread.ManagedThreadId;
        private readonly int instructionBudget;
        private Script script;
        private readonly ResourceScope gameScope;
        private DevelopmentSession development;
        private bool disposing;

        public LuaScheduler Scheduler { get; }
        public AssetService Assets { get; }
        public EntityService Entities { get; }
        public CharacterService Characters { get; }
        public SceneService Scenes { get; }
        public GameFlow States { get; }
        public GameFlow Modes { get; }
        internal CameraService Cameras { get; }
        internal NetworkService Network { get; }
        internal InputService Inputs { get; }
        internal BehaviorService Behaviors { get; }
        internal PresentationService Presentation { get; }

        public LuaRuntime(GameManifest manifest, IGameLog log, Action<int> requestQuit,
            ResourceScope scope, IAssetProvider provider, IReadOnlyDictionary<string, string> sources = null, string storageRoot = null)
        {
            var diagnosticLog = log as DiagnosticGameLog ?? new DiagnosticGameLog(log);
            log = diagnosticLog;
            gameScope = scope ?? throw new ArgumentNullException(nameof(scope));
            instructionBudget = manifest.settings.instructionBudget;
            // No file loading, OS access, dynamic evaluation, or script-created coroutines.
            // The engine creates coroutines internally to enforce an instruction budget.
            var modules = CoreModules.Preset_HardSandbox | CoreModules.Metatables | CoreModules.ErrorHandling | CoreModules.Coroutine;
            script = new Script(modules);
            script.Options.DebugPrint = log.Info;
            script.Options.CheckThreadAccess = true;
            script.Options.ColonOperatorClrCallbackBehaviour = ColonOperatorBehaviour.TreatAsColon;
            try
            {
                new LuaBindingRegistry(manifest, log, requestQuit).Register(script);
                Scheduler = new LuaScheduler(script, instructionBudget);
                Assets = new AssetService(script, Scheduler, provider, manifest.settings.startupTimeoutSeconds, scope);
                var moduleCache = new LuaModuleCache(manifest.scripts.modulePrefix, sources);
                var stageTwo = new StageTwoBindings(script, scope, Scheduler, Assets, moduleCache);
                stageTwo.Register();
                Entities = new EntityService(script, scope, log, (owner, callback, arguments) => Scheduler.RunScoped(owner, () => Invoke(callback, arguments)), () => Scheduler.CurrentScope);
                new EntityBindings(script, Entities, Scheduler, Assets, stageTwo.Scope).Register();
                Characters = new CharacterService(script, Entities, Assets, Scheduler);
                new CharacterBindings(script, Characters, Entities, Scheduler, stageTwo.Scope).Register();
                Scenes = new SceneService(script, Scheduler, scope, Entities, log, manifest.settings.startupTimeoutSeconds,
                    stageTwo.ManagedScope, stageTwo.Scope);
                Entities.ConfigureScenes(Scenes.ScopeFor, Scenes.SceneFor);
                Scenes.Register();
                var physicsExtensions = new PhysicsExtensions(script, Entities, stageTwo.Scope);
                Network = new NetworkService(script, Entities, Characters, Assets, Scheduler, scope, log, () => Scenes.HasPendingOperations || physicsExtensions.HasWorlds);
                Network.ConfigureDeployment(manifest.deployment);
                Network.Register();
                Cameras = new CameraService(script, Entities, Characters, Assets, Scheduler, stageTwo.Scope);
                Cameras.Register();
                Inputs = new InputService(script, Characters, Entities, Assets, Scheduler, stageTwo.Scope, storageRoot ?? UnityEngine.Application.persistentDataPath, manifest.id);
                Inputs.Register();
                Cameras.BeforeRelease = Inputs.BeforeRelease;
                new PhysicsBindings(script, Entities).Register();
                physicsExtensions.Register();
                new AnimationBindings(script, Entities, Assets, Scheduler).Register();
                new PlayableService(script, Entities, Assets, Scheduler, stageTwo.Scope).Register();
                Presentation = new PresentationService(script, Assets, Entities, Scheduler, log, stageTwo.Scope);
                var persistence = new PersistenceService(script, manifest, storageRoot ?? UnityEngine.Application.persistentDataPath);
                persistence.Register();
                new WorldCheckpointService(script, Entities).Register();
                Behaviors = new BehaviorService(script, Entities, Characters, Network, Scheduler, log, stageTwo.Scope, Assets, persistence, Presentation);
                Behaviors.Register();
                Network.ConfigureWorldArchives(Behaviors);
                new WorldArchiveService(script, Entities, Characters, Behaviors, Scenes, Assets, Scheduler, persistence, stageTwo.Scope).Register();
                new SaveMigrationService(script, Invoke).Register();
                new LocalizationService(script, Assets, Scheduler, Entities.Events, stageTwo.Scope).Register();
                new SettingsService(script, persistence, Entities.Events).Register();
                States = new GameFlow(script, Scheduler, scope, Entities.Events, log, InvokeScoped, stageTwo.ManagedScope, false);
                Modes = new GameFlow(script, Scheduler, scope, Entities.Events, log, InvokeScoped, stageTwo.ManagedScope, true);
                States.Register();
                Modes.Register();
                development = new DevelopmentSession(script, Scheduler, scope, moduleCache);
                development.Register();
                ExecutionPolicy.Install(script);
                var diagnostics = new DiagnosticsService(script, Scheduler, Entities, scope, diagnosticLog);
                diagnostics.Register();
                development.SetApiContracts(diagnostics.ContractSnapshot);
                development.SetReportExporter(diagnostics.ExportReport);
            }
            catch (Exception startupFailure)
            {
                try { Dispose(); }
                catch (Exception cleanupFailure) { throw new AggregateException("VM startup and cleanup failed.", startupFailure, cleanupFailure); }
                throw;
            }
        }

        private void InvokeScoped(ResourceScope scope, DynValue callback, DynValue[] arguments)
        {
            Scheduler.RunScoped(scope, () => Invoke(callback, arguments));
        }

        /// <summary>Executes a named source chunk and returns its result.</summary>
        public DynValue Execute(string source, string sourceName)
        {
            EnsureAccess();
            return Invoke(script.LoadString(source, null, sourceName));
        }

        /// <summary>Calls a Lua function and refuses suspension in synchronous callbacks.</summary>
        public DynValue Invoke(DynValue function, params DynValue[] arguments)
        {
            EnsureAccess();
            if (function == null || function.Type != DataType.Function)
            {
                throw new ArgumentException("Expected a Lua function.", nameof(function));
            }

            using var policy = ExecutionPolicy.Enter(Scheduler.CurrentScope ?? gameScope);
            var coroutine = script.CreateCoroutine(function).Coroutine;
            coroutine.AutoYieldCounter = instructionBudget;
            var result = coroutine.Resume(arguments);
            if (coroutine.State != CoroutineState.Dead)
            {
                throw new ScriptRuntimeException(coroutine.State == CoroutineState.ForceSuspended
                    ? $"Lua instruction budget exceeded ({instructionBudget})."
                    : "This Lua callback cannot yield; use Task.start.");
            }

            return result;
        }

        /// <summary>Creates the game context without exposing Unity or CLR objects.</summary>
        public DynValue CreateContext(GameManifest manifest, string platform, bool headless)
        {
            EnsureAccess();
            var context = new Table(script);
            context.Set("gameId", DynValue.NewString(manifest.id));
            context.Set("gameName", DynValue.NewString(manifest.name));
            context.Set("gameVersion", DynValue.NewString(manifest.version));
            context.Set("engineVersion", DynValue.NewString(GameManifest.EngineVersion));
            context.Set("platform", DynValue.NewString(platform));
            context.Set("headless", DynValue.NewBoolean(headless));
            context.Set("requireSignedAdmission", DynValue.NewBoolean(manifest.deployment?.requireSignedAdmission == true));
            context.Set("networkPolicy", DynValue.NewString(manifest.deployment?.networkPolicy ?? "development"));
            return DynValue.NewTable(context);
        }

        /// <summary>Prevents new work and cancels pending work before native services are torn down.</summary>
        internal void BeginShutdown()
        {
            gameScope.StopAllocations();
            Scheduler?.Quiesce();
        }

        /// <summary>Releases the engine's reference to the interpreter.</summary>
        public void Dispose()
        {
            if (Thread.CurrentThread.ManagedThreadId != ownerThreadId)
            {
                throw new InvalidOperationException("The Lua VM must be disposed on its owning thread.");
            }

            if (disposing || script == null) return;
            disposing = true;
            var failures = new List<Exception>();
            void Release(IDisposable service)
            {
                try { service?.Dispose(); }
                catch (Exception exception) { failures.Add(exception); }
            }
            try
            {
                try { BeginShutdown(); } catch (Exception exception) { failures.Add(exception); }
                Release(development);
                Release(Behaviors);
                Release(Presentation);
                Release(Network);
                Release(Modes);
                Release(States);
                Release(Cameras);
                Release(Inputs);
                Release(Entities);
                Release(Scenes);
                Release(Scheduler);
            }
            finally { script = null; }
            if (failures.Count != 0) throw new AggregateException("Errors disposing Lua runtime.", failures);
        }

        private void EnsureAccess()
        {
            if (Thread.CurrentThread.ManagedThreadId != ownerThreadId)
            {
                throw new InvalidOperationException("Lua may only execute on the owning thread.");
            }

            if (script == null)
            {
                throw new ObjectDisposedException(nameof(LuaRuntime));
            }
        }
    }
}
