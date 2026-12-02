using System;
using System.Collections.Generic;
using System.Linq;
using MoonSharp.Interpreter;
using Unity.Netcode;
using UnityEngine.SceneManagement;
using static Horizen.Entities.LuaValues;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        private readonly HashSet<string> networkScenes = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> loadedNetworkScenes = new HashSet<string>(StringComparer.Ordinal);
        private NetworkSceneManager nativeSceneManager;
        private SceneChange sceneChange;
        private bool sceneFault;
        private UnityEngine.AsyncOperation mapCleanup;
        private string activeMap;

        /// <summary>Registers build-scene based synchronized map operations; the bootstrap remains loaded.</summary>
        private void RegisterNetworkScenes(Table network)
        {
            var module = new Table(script);
            network.Set("Scenes", DynValue.NewTable(module));
            Bind(module, "configure", 1, 1, a => ConfigureNetworkScenes(Table(a[0])));
            Bind(module, "getConfigured", 0, 0, a => List(networkScenes.OrderBy(x => x, StringComparer.Ordinal).Select(DynValue.NewString)));
            Bind(module, "getLoaded", 0, 0, a => List(networkScenes.Where(IsSceneLoaded).OrderBy(x => x, StringComparer.Ordinal).Select(DynValue.NewString)));
            Bind(module, "getStatus", 0, 0, a => Row(("busy", DynValue.NewBoolean(sceneChange != null)), ("fault", DynValue.NewBoolean(sceneFault)), ("map", activeMap == null ? DynValue.Nil : DynValue.NewString(activeMap))));
            Bind(module, "load", 1, 1, a => ChangeScene(String(a[0]), false, false));
            Bind(module, "unload", 1, 1, a => ChangeScene(String(a[0]), true, false));
            Bind(module, "transition", 1, 1, a => ChangeScene(String(a[0]), false, true));
            Bind(module, "cleanup", 0, 0, a => CleanupNetworkScenes());
        }

        private DynValue ConfigureNetworkScenes(Table options)
        {
            if (recipeDirect && options.Length != 0) throw new InvalidOperationException("Recipe-direct deployment does not allow synchronized native scenes.");
            Idle();
            if (sceneBusy() || mapCleanup != null && !mapCleanup.isDone || loadedNetworkScenes.Any(IsSceneLoaded)) throw new InvalidOperationException("Finish scene operations and clean up previous maps first.");
            if (options.MetaTable != null || options.Length > 64 || options.Pairs.Count() != options.Length) throw new ArgumentException("Expected a dense list of at most 64 build scene names.");
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 1; i <= options.Length; i++)
            {
                var name = String(options.Get(i));
                if (name.Length > 128 || name.Contains("/") || name.Contains("\\") || name.EndsWith(".unity", StringComparison.OrdinalIgnoreCase) || !names.Add(name)) throw new ArgumentException("Expected distinct build scene names without paths.");
                var matches = 0;
                for (var index = 0; index < SceneManager.sceneCountInBuildSettings; index++)
                    if (System.IO.Path.GetFileNameWithoutExtension(SceneUtility.GetScenePathByBuildIndex(index)) == name) matches++;
                if (matches != 1 || IsSceneLoaded(name)) throw new ArgumentException("Scene must have a unique enabled build entry and must not already be loaded: " + name);
            }
            networkScenes.Clear();
            foreach (var name in names) networkScenes.Add(name);
            manager.NetworkConfig.EnableSceneManagement = names.Count > 0;
            return DynValue.True;
        }

        private static bool IsSceneLoaded(string name)
        {
            var scene = SceneManager.GetSceneByName(name);
            return scene.IsValid() && scene.isLoaded;
        }

        private void CheckNetworkSceneStartup()
        {
            if (mapCleanup != null && !mapCleanup.isDone || loadedNetworkScenes.Any(IsSceneLoaded) || networkScenes.Any(IsSceneLoaded)) throw new InvalidOperationException("Clean up previous synchronized maps before starting a new session.");
        }

        private void StartNetworkScenes()
        {
            sceneFault = false;
            activeMap = null;
            if (!manager.NetworkConfig.EnableSceneManagement || networkScenes.Count == 0) return;
            nativeSceneManager = manager.SceneManager ?? throw new InvalidOperationException("NGO scene management unavailable.");
            nativeSceneManager.OnSceneEvent += OnNetworkSceneEvent;
            foreach (var name in networkScenes.Where(IsSceneLoaded)) loadedNetworkScenes.Add(name);
        }

        private void StopNetworkScenes()
        {
            if (nativeSceneManager != null) nativeSceneManager.OnSceneEvent -= OnNetworkSceneEvent;
            nativeSceneManager = null;
            foreach (var name in networkScenes.Where(IsSceneLoaded)) loadedNetworkScenes.Add(name);
            sceneChange = null;
            activeMap = null;
            sceneFault = false;
        }

        private void OnNetworkSceneEvent(SceneEvent value)
        {
            if (!networkScenes.Contains(value.SceneName ?? "")) return;
            var type = value.SceneEventType;
            if (type == SceneEventType.LoadComplete && IsSceneLoaded(value.SceneName)) loadedNetworkScenes.Add(value.SceneName);
            if (type == SceneEventType.UnloadComplete && !IsSceneLoaded(value.SceneName)) loadedNetworkScenes.Remove(value.SceneName);
            if (type != SceneEventType.LoadEventCompleted && type != SceneEventType.UnloadEventCompleted) return;
            var failed = value.ClientsThatTimedOut != null && value.ClientsThatTimedOut.Count > 0;
            if (type == SceneEventType.LoadEventCompleted && IsSceneLoaded(value.SceneName)) loadedNetworkScenes.Add(value.SceneName);
            if (type == SceneEventType.UnloadEventCompleted && !IsSceneLoaded(value.SceneName)) loadedNetworkScenes.Remove(value.SceneName);
            var change = sceneChange;
            if (change != null && change.Name == value.SceneName && change.Unload == (type == SceneEventType.UnloadEventCompleted))
            {
                change.Completed = true;
                change.Failed = failed;
            }
            if (failed) sceneFault = true;
            Emit("network.sceneCompleted", Row(("name", DynValue.NewString(value.SceneName)), ("loaded", DynValue.NewBoolean(type == SceneEventType.LoadEventCompleted)), ("success", DynValue.NewBoolean(!failed)), ("timedOut", List((value.ClientsThatTimedOut == null ? Enumerable.Empty<ulong>() : value.ClientsThatTimedOut).Select(Id)))));
        }

        private void BeginSceneChange(SceneChange change, string name, bool unload)
        {
            change.Name = name;
            change.Unload = unload;
            change.Completed = false;
            change.Failed = false;
            change.Deadline = scheduler.RealTime + 180;
            var status = unload ? nativeSceneManager.UnloadScene(SceneManager.GetSceneByName(name)) : nativeSceneManager.LoadScene(name, LoadSceneMode.Additive);
            if (status != SceneEventProgressStatus.Started) throw new InvalidOperationException("NGO scene operation rejected: " + status);
        }

        private DynValue ChangeScene(string name, bool unload, bool transition)
        {
            Server(); RequireVariableSession();
            if (nativeSceneManager == null || sceneChange != null || sceneFault || !networkScenes.Contains(name)) throw new InvalidOperationException("Configure synchronized scenes before connection; another operation is active or scene recovery is required.");
            if (unload && (!loadedNetworkScenes.Contains(name) || !IsSceneLoaded(name))) throw new InvalidOperationException("Only a loaded synchronized map can be unloaded.");
            if (!unload && IsSceneLoaded(name)) throw new InvalidOperationException("Map already loaded.");
            var change = new SceneChange { Previous = transition ? activeMap : null, Next = name, Transition = transition };
            sceneChange = change;
            try
            {
                BeginSceneChange(change, name, unload);
                return scheduler.Token(scheduler.CreateOperation(wireScope, op =>
                {
                    if (change.Failed) throw new InvalidOperationException("One or more peers failed to synchronize the scene. Stop the session and clean up maps.");
                    if (!change.Completed)
                    {
                        if (scheduler.RealTime >= change.Deadline) { sceneFault = true; throw new TimeoutException("NGO scene completion timed out."); }
                        return;
                    }
                    if (!change.Unload)
                    {
                        if (!IsSceneLoaded(change.Name)) { sceneFault = true; throw new InvalidOperationException("Synchronized scene missing locally."); }
                        if (change.Transition)
                        {
                            activeMap = change.Next;
                            if (change.Previous != null && change.Previous != change.Next && IsSceneLoaded(change.Previous))
                            {
                                try { BeginSceneChange(change, change.Previous, true); }
                                catch { sceneFault = true; throw; }
                                return;
                            }
                        }
                    }
                    else
                    {
                        if (IsSceneLoaded(change.Name)) { sceneFault = true; throw new InvalidOperationException("Synchronized scene did not unload locally."); }
                        if (activeMap == change.Name) activeMap = null;
                    }
                    change.Success = true;
                    op.Complete(Row(("name", DynValue.NewString(change.Next)), ("loaded", DynValue.NewBoolean(IsSceneLoaded(change.Next)))));
                }, () =>
                {
                    // Native scene operations cannot be cancelled. Fail closed until shutdown if Lua abandoned one.
                    if (sceneChange == change) { if (!change.Success) sceneFault = true; sceneChange = null; }
                }));
            }
            catch { sceneChange = null; throw; }
        }

        private DynValue CleanupNetworkScenes()
        {
            Idle();
            if (sceneBusy()) throw new InvalidOperationException("Another scene operation is active.");
            var remaining = new Queue<string>(loadedNetworkScenes.Where(IsSceneLoaded));
            if (mapCleanup != null && !mapCleanup.isDone) throw new InvalidOperationException("Previous map cleanup is still completing.");
            mapCleanup = null;
            pending = true;
            try
            {
                return scheduler.Token(scheduler.CreateOperation(root, op =>
                {
                    if (mapCleanup != null && !mapCleanup.isDone) return;
                    if (remaining.Count == 0) { loadedNetworkScenes.RemoveWhere(x => !IsSceneLoaded(x)); op.Complete(DynValue.True); return; }
                    var name = remaining.Dequeue();
                    if (!IsSceneLoaded(name)) return;
                    if (SceneManager.GetActiveScene().name == name) throw new InvalidOperationException("Switch to the bootstrap scene before cleanup.");
                    mapCleanup = SceneManager.UnloadSceneAsync(SceneManager.GetSceneByName(name));
                    if (mapCleanup == null) throw new InvalidOperationException("Scene cleanup was rejected.");
                }, () => { pending = false; }));
            }
            catch { pending = false; throw; }
        }

        private sealed class SceneChange
        {
            internal string Name, Next, Previous;
            internal bool Unload, Completed, Failed, Transition, Success;
            internal double Deadline;
        }
    }
}
