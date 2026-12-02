using System;
using Horizen.Assets;
using Horizen.Configuration;
using MoonSharp.Interpreter;
using UnityEngine;
using UnityEngine.Rendering;

namespace Horizen.Core
{
    /// <summary>Persistent Unity lifecycle driver and startup content coordinator.</summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-10000)]
    public sealed class EngineRuntime : MonoBehaviour
    {
        private GameApplication game;
        private GameManifest manifest;
        private StartupContentLoader startup;
        private double deadline;
        private bool subscribed;
        private bool paused;
        private bool focused;
        private bool settingsApplied;
        private bool faultExitRequested;
        private int previousFrameRate;
        private float previousFixedTimeStep;
        private bool previousRunInBackground;

        public GameState State => game?.State ?? GameState.Created;

        internal void Initialize()
        {
            if (game != null) return;
            var provider = new AddressablesAssetProvider();
            game = new GameApplication(new UnityGameLog(), provider);
            game.BeginStartup();
            try
            {
                manifest = GameManifest.Load();
                ApplySettings();
                focused = Application.isFocused;
                Application.lowMemory += OnLowMemory;
                subscribed = true;
                deadline = Time.realtimeSinceStartupAsDouble + manifest.settings.startupTimeoutSeconds;
                startup = new StartupContentLoader(manifest, provider, game.Scope);
            }
            catch (Exception exception)
            {
                game.Fail(exception);
                ReleaseResources();
            }
        }

        private void Update()
        {
            ProcessQuit();
            if (State == GameState.Starting)
            {
                try
                {
                    if (Time.realtimeSinceStartupAsDouble >= deadline) throw new TimeoutException("Horizen startup timed out.");
                    if (startup != null)
                    {
                        startup.Poll();
                        if (!startup.IsDone) return;
                        var source = startup.EntrySource;
                        var sources = startup.Sources;
                        startup.Dispose();
                        startup = null;
                        game.Start(manifest, source, Application.platform.ToString(),
                            SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null, sources);
                        AfterDispatch();
                        return;
                    }
                }
                catch (Exception exception) { game.Fail(exception); }
            }
            game?.Tick(Time.deltaTime, Time.unscaledDeltaTime);
            game?.Dispatch("update", DynValue.NewNumber(Time.deltaTime));
            AfterDispatch();
        }

        private void FixedUpdate()
        {
            game?.TickFixed();
            game?.Dispatch("fixedUpdate", DynValue.NewNumber(Time.fixedDeltaTime));
            AfterDispatch();
        }

        private void LateUpdate()
        {
            game?.Dispatch("lateUpdate", DynValue.NewNumber(Time.deltaTime));
            AfterDispatch();
        }

        private void OnApplicationPause(bool value)
        {
            if (paused == value) return;
            paused = value;
            game?.Dispatch(value ? "onPause" : "onResume");
            AfterDispatch();
        }

        private void OnApplicationFocus(bool value)
        {
            if (focused == value) return;
            focused = value;
            game?.Dispatch("onFocusChanged", DynValue.NewBoolean(value));
            AfterDispatch();
        }

        private void OnLowMemory()
        {
            game?.Dispatch("onLowMemory");
            AfterDispatch();
        }

        private void OnApplicationQuit() => Stop("applicationQuit");

        private void OnDestroy()
        {
            Stop("destroyed");
            EngineBootstrapper.Release(this);
        }

        private void AfterDispatch()
        {
            if (State == GameState.Faulted)
            {
                ReleaseResources();
                if (!faultExitRequested && !Application.isEditor && (manifest?.deployment?.exitOnFault == true || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null))
                {
                    faultExitRequested = true;
                    Application.Quit(1);
                }
            }
            ProcessQuit();
        }

        private void ProcessQuit()
        {
            if (game == null || !game.QuitRequested || (State != GameState.Running && State != GameState.Starting)) return;
            var code = game.ExitCode;
            Stop("requested");
            Application.Quit(code);
        }

        private void Stop(string reason)
        {
            game?.Stop(reason);
            ReleaseResources();
        }

        private void ApplySettings()
        {
            previousFrameRate = Application.targetFrameRate;
            previousFixedTimeStep = Time.fixedDeltaTime;
            previousRunInBackground = Application.runInBackground;
            settingsApplied = true;
            Application.targetFrameRate = manifest.settings.targetFrameRate;
            Time.fixedDeltaTime = manifest.settings.fixedTimeStep;
            Application.runInBackground = manifest.settings.runInBackground;
        }

        private void ReleaseResources()
        {
            var pending = startup;
            startup = null;
            try { pending?.Dispose(); }
            catch (Exception exception) { Debug.LogException(exception); }
            if (subscribed)
            {
                Application.lowMemory -= OnLowMemory;
                subscribed = false;
            }
            if (settingsApplied)
            {
                Application.targetFrameRate = previousFrameRate;
                Time.fixedDeltaTime = previousFixedTimeStep;
                Application.runInBackground = previousRunInBackground;
                settingsApplied = false;
            }
        }
    }
}
