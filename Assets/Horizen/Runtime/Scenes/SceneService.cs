using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Horizen.Core;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;
using static Horizen.Entities.LuaValues;

namespace Horizen.Scenes
{
    /// <summary>Owns additive Addressable scenes, their handles and their resource scopes.</summary>
    public sealed class SceneService : IDisposable
    {
        private readonly Script script;
        private readonly LuaScheduler scheduler;
        private readonly ResourceScope root;
        private readonly IGameLog log;
        private readonly EntityService entities;
        private readonly Func<ResourceScope, DynValue> scopeHandle;
        private readonly Func<CallbackArguments, int, ResourceScope> resolveScope;
        private readonly Dictionary<string, SceneRecord> records = new Dictionary<string, SceneRecord>(StringComparer.Ordinal);
        private readonly ConditionalWeakTable<Table, SceneRecord> handles = new ConditionalWeakTable<Table, SceneRecord>();
        private readonly Scene fallback;
        private readonly double timeout;
        private static readonly HashSet<SceneRecord> nativePending = new HashSet<SceneRecord>();
        private bool disposed;
        private bool transitioning;
        private int pendingMutations;
        internal bool HasPendingOperations => transitioning || pendingMutations != 0 || nativePending.Count != 0;

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetNativePending() => nativePending.Clear();
        public event Action<string, ResourceScope, DynValue> Lifecycle;

        internal SceneService(Script script, LuaScheduler scheduler, ResourceScope root, EntityService entities,
            IGameLog log, double timeout, Func<ResourceScope, DynValue> scopeHandle,
            Func<CallbackArguments, int, ResourceScope> resolveScope)
        {
            this.script = script;
            this.scheduler = scheduler;
            this.root = root;
            this.entities = entities;
            this.log = log;
            this.timeout = timeout;
            this.scopeHandle = scopeHandle;
            this.resolveScope = resolveScope;
            fallback = SceneManager.GetActiveScene();
            SceneManager.sceneUnloaded += OnNativeUnloaded;
        }

        internal void Register()
        {
            var module = new Table(script);
            script.Globals.Set("Scenes", DynValue.NewTable(module));
            Bind(module, "load", 1, 3, args =>
            {
                CheckTransition();
                return scheduler.Token(Load(String(args[0]), args.Count < 2 || args[1].IsNil() || Boolean(args[1]), resolveScope(args, 2)));
            });
            Bind(module, "unload", 1, 1, args => { CheckTransition(); return scheduler.Token(Unload(Resolve(args[0]), root)); });
            Bind(module, "activate", 1, 1, args => { CheckTransition(); return scheduler.Token(Activate(Resolve(args[0]), root)); });
            Bind(module, "find", 1, 1, args => records.TryGetValue(String(args[0]), out var record) && record.Ready ? record.Token : DynValue.Nil);
            Bind(module, "getActive", 0, 0, args => Active()?.Token ?? DynValue.Nil);
            Bind(module, "getAll", 0, 0, args =>
            {
                var list = new Table(script);
                var index = 0;
                foreach (var record in records.Values)
                    if (record.Ready) list.Set(++index, record.Token);
                return DynValue.NewTable(list);
            });
            Bind(module, "isLoaded", 1, 1, args => DynValue.NewBoolean(Resolve(args[0]).Ready));
            Bind(module, "getScope", 1, 1, args => scopeHandle(RequireReady(Resolve(args[0])).Scope));
            Bind(module, "getRoots", 1, 1, args =>
            {
                var list = new Table(script);
                var index = 0;
                foreach (var item in RequireReady(Resolve(args[0])).Scene.GetRootGameObjects())
                {
                    var entity = entities.Wrap(item);
                    if (!entity.IsNil()) list.Set(++index, entity);
                }
                return DynValue.NewTable(list);
            });
            Bind(module, "getAddress", 1, 1, args => DynValue.NewString(Resolve(args[0]).Address));
            Bind(module, "transition", 1, 1, args => scheduler.Token(Transition(String(args[0]))));
        }

        private void CheckTransition()
        {
            if (Horizen.Networking.NetworkAuthority.SessionActive) throw new ScriptRuntimeException("Use Network.Scenes for synchronized build scenes; local Addressables transitions are disabled during a network session.");
            if (disposed || transitioning) throw new ScriptRuntimeException("Scene transition pending or service closed.");
            foreach (var pending in nativePending)
                if (!records.TryGetValue(pending.Address, out var local) || local != pending)
                    throw new ScriptRuntimeException("A previous VM is draining a native scene operation.");
        }

        private LuaOperation Transition(string address)
        {
            CheckTransition();
            if (pendingMutations != 0) throw new ScriptRuntimeException("Another scene operation is pending.");
            foreach (var record in records.Values)
                if (!record.Ready) throw new ScriptRuntimeException("Another scene operation is pending.");
            transitioning = true;
            LuaOperation loading = null;
            LuaOperation unloading = null;
            var previous = Active();
            try
            {
                return scheduler.CreateOperation(root, operation =>
                {
                    if (previous != null && previous.Address == address)
                    {
                        operation.Complete(previous.Token);
                        return;
                    }
                    if (loading == null)
                    {
                        loading = records.TryGetValue(address, out var existing)
                            ? Activate(existing, root) : Load(address, true, root);
                    }
                    if (!loading.IsDone) return;
                    if (loading.Error != null) throw new InvalidOperationException(loading.Error);
                    if (previous != null)
                    {
                        unloading ??= Unload(previous, root);
                        if (!unloading.IsDone) return;
                        if (unloading.Error != null) throw new InvalidOperationException(unloading.Error);
                    }
                    operation.Complete(loading.Result);
                }, () =>
                {
                    loading?.Dispose();
                    unloading?.Dispose();
                    transitioning = false;
                });
            }
            catch { transitioning = false; throw; }
        }

        private LuaOperation Load(string address, bool activate, ResourceScope caller)
        {
            if (disposed) throw new ObjectDisposedException(nameof(SceneService));
            if (records.ContainsKey(address)) throw new ScriptRuntimeException("Scene is already loading or loaded: " + address);
            if (records.Count >= 64) throw new ScriptRuntimeException("Too many managed scenes.");
            var record = new SceneRecord(address, root.CreateChild("scene:" + address));
            var table = new Table(script);
            table.Set("address", DynValue.NewString(address));
            record.Token = DynValue.NewTable(table);
            handles.Add(table, record);
            records.Add(address, record);
            nativePending.Add(record);
            var deadline = scheduler.RealTime + timeout;
            var committed = false;
            var previous = SceneManager.GetActiveScene();
            pendingMutations++;
            try
            {
                return scheduler.CreateOperation(caller, operation =>
                {
                    if (!record.Load.IsValid())
                    {
                        Notify("onSceneLoading", record, record.Scope);
                        if (operation.IsDone) return;
                        record.Load = Addressables.LoadSceneAsync(address, LoadSceneMode.Additive, true);
                    }
                    if (!record.Load.IsDone)
                    {
                        if (scheduler.RealTime >= deadline) throw new TimeoutException("Scene load timed out: " + address);
                        return;
                    }
                    if (record.Load.Status != AsyncOperationStatus.Succeeded)
                        throw record.Load.OperationException ?? new InvalidOperationException("Scene load failed: " + address);
                    record.Scene = record.Load.Result.Scene;
                    record.Ready = true;
                    Notify("onSceneLoaded", record, record.Scope);
                    if (operation.IsDone) return;
                    if (activate) SetActive(record);
                    if (operation.IsDone) return;
                    committed = true;
                    nativePending.Remove(record);
                    operation.Complete(record.Token);
                }, () =>
                {
                    pendingMutations--;
                    if (committed) return;
                    if (record.Scene.IsValid() && SceneManager.GetActiveScene() == record.Scene && previous.IsValid() && previous.isLoaded)
                        SceneManager.SetActiveScene(previous);
                    Abandon(record);
                });
            }
            catch { pendingMutations--; Abandon(record); throw; }
        }

        private LuaOperation Activate(SceneRecord record, ResourceScope owner)
        {
            pendingMutations++;
            try
            {
                return scheduler.CreateOperation(owner, operation =>
                {
                    SetActive(RequireReady(record));
                    operation.Complete(record.Token);
                }, () => pendingMutations--);
            }
            catch { pendingMutations--; throw; }
        }

        private LuaOperation Unload(SceneRecord record, ResourceScope owner)
        {
            RequireReady(record);
            var started = false;
            AsyncOperationHandle<SceneInstance> unloading = default;
            var deadline = scheduler.RealTime + timeout;
            pendingMutations++;
            try
            {
                return scheduler.CreateOperation(owner, operation =>
                {
                    if (!started)
                    {
                        RequireReady(record);
                        Notify("onSceneUnloading", record, record.Scope);
                        if (operation.IsDone) return;
                        SelectFallback(record);
                        record.Ready = false;
                        record.Unloading = true;
                        nativePending.Add(record);
                        started = true;
                        Close(record.Scope);
                        unloading = Addressables.UnloadSceneAsync(record.Load, false);
                        record.Load = default;
                    }
                    if (!unloading.IsDone)
                    {
                        if (scheduler.RealTime >= deadline) throw new TimeoutException("Scene unload timed out: " + record.Address);
                        return;
                    }
                    if (unloading.Status != AsyncOperationStatus.Succeeded)
                        throw unloading.OperationException ?? new InvalidOperationException("Scene unload failed: " + record.Address);
                    Notify("onSceneUnloaded", record, root);
                    operation.Complete(DynValue.True);
                }, () =>
                {
                    pendingMutations--;
                    if (!started) return;
                    if (unloading.IsValid())
                    {
                        if (unloading.IsDone) FinishUnload(record, unloading);
                        else unloading.Completed += handle => FinishUnload(record, handle);
                    }
                    else Abandon(record);
                });
            }
            catch { pendingMutations--; throw; }
        }

        private void FinishUnload(SceneRecord record, AsyncOperationHandle<SceneInstance> handle)
        {
            var succeeded = handle.IsValid() && handle.Status == AsyncOperationStatus.Succeeded;
            try { if (handle.IsValid()) Addressables.Release(handle); }
            catch (Exception exception) { log.Error(exception.ToString()); }
            if (succeeded) Remove(record);
            else
            {
                log.Error("Scene unload failed: " + record.Address);
                DrainNativeFallback(record, record.Scene);
            }
        }

        private void DrainNativeFallback(SceneRecord record, Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) { Remove(record); return; }
            try
            {
                var operation = SceneManager.UnloadSceneAsync(scene);
                if (operation == null) throw new InvalidOperationException("Native fallback unload was refused.");
                void Finish(UnityEngine.AsyncOperation _)
                {
                    if (!scene.IsValid() || !scene.isLoaded) Remove(record);
                    else log.Error("Scene still loaded; retaining scene drain barrier: " + record.Address);
                }
                if (operation.isDone) Finish(operation);
                else operation.completed += Finish;
            }
            catch (Exception exception) { log.Error("Scene drain requires native cleanup or a Play Mode restart: " + exception.Message); }
        }

        private void SetActive(SceneRecord record)
        {
            var previous = SceneManager.GetActiveScene();
            if (!SceneManager.SetActiveScene(record.Scene)) throw new InvalidOperationException("Could not activate scene: " + record.Address);
            try { Notify("onSceneActivated", record, record.Scope); }
            catch
            {
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                throw;
            }
        }

        private void SelectFallback(SceneRecord record)
        {
            if (SceneManager.GetActiveScene() != record.Scene) return;
            if (fallback.IsValid() && fallback.isLoaded && fallback != record.Scene)
            {
                SceneManager.SetActiveScene(fallback);
                return;
            }
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var candidate = SceneManager.GetSceneAt(i);
                if (candidate != record.Scene && candidate.isLoaded && SceneManager.SetActiveScene(candidate)) return;
            }
        }

        private void Notify(string name, SceneRecord record, ResourceScope owner)
        {
            Lifecycle?.Invoke(name, owner, record.Token);
            entities.Events.Emit("global:scene." + name.Substring(7).ToLowerInvariant(), record.Token);
        }

        private SceneRecord Active()
        {
            var scene = SceneManager.GetActiveScene();
            foreach (var record in records.Values)
                if (record.Ready && record.Scene == scene) return record;
            return null;
        }

        /// <summary>Finds the portable Addressable source for a managed, ready scene.</summary>
        internal string ArchiveAddress(Scene scene)
        {
            foreach (var record in records.Values)
                if (record.Ready && record.Scene == scene) return record.Address;
            return null;
        }

        internal bool ArchiveSceneLoaded(string address) => records.TryGetValue(address, out var record) && record.Ready && record.Scene.isLoaded;

        internal LuaOperation OpenArchiveScene(string address, ResourceScope owner)
        {
            CheckTransition();
            if (HasPendingOperations) throw new InvalidOperationException("Wait for scene operations before restoring an archive.");
            return records.TryGetValue(address, out var record) ? Activate(RequireReady(record), owner) : Load(address, true, owner);
        }

        /// <summary>Returns to the previous scene and drains only a scene created by a failed archive.</summary>
        internal void RollbackArchiveScene(string address, bool created, Scene previous)
        {
            try
            {
                if (previous.IsValid() && previous.isLoaded && SceneManager.GetActiveScene() != previous && !SceneManager.SetActiveScene(previous))
                    throw new InvalidOperationException("Could not reactivate the previous scene.");
            }
            finally
            {
                if (created && records.TryGetValue(address, out var record) && record.Ready && !record.Unloading) Abandon(record);
            }
        }

        internal ResourceScope ScopeFor(Scene scene)
        {
            foreach (var record in records.Values)
                if (record.Ready && record.Scene == scene) return record.Scope;
            return null;
        }

        internal Scene SceneFor(ResourceScope scope)
        {
            foreach (var record in records.Values)
                if (scope.IsWithin(record.Scope))
                {
                    if (!record.Ready) throw new ScriptRuntimeException("Scene is not ready for entity creation.");
                    return record.Scene;
                }
            return default;
        }

        private SceneRecord Resolve(DynValue value)
        {
            if (value.Type != DataType.Table || !handles.TryGetValue(value.Table, out var record))
                throw new ScriptRuntimeException("Expected a Horizen scene handle.");
            return record;
        }

        private static SceneRecord RequireReady(SceneRecord record)
        {
            if (!record.Ready || record.Scope.IsDisposed || !record.Scene.isLoaded)
                throw new ScriptRuntimeException("Scene is not loaded.");
            return record;
        }

        private void OnNativeUnloaded(Scene scene)
        {
            foreach (var record in new List<SceneRecord>(records.Values))
            {
                if (record.Scene != scene || record.Unloading) continue;
                record.Ready = false;
                Close(record.Scope);
                // Addressables handles native scene-unload notification itself.
                record.Load = default;
                Remove(record);
            }
        }

        private void Abandon(SceneRecord record)
        {
            nativePending.Add(record);
            record.Ready = false;
            SelectFallback(record);
            Close(record.Scope);
            var handle = record.Load;
            record.Load = default;
            if (!handle.IsValid()) { DrainNativeFallback(record, record.Scene); return; }
            record.Unloading = true;
            void Release(AsyncOperationHandle<SceneInstance> completed)
            {
                try
                {
                    if (!completed.IsValid()) { Remove(record); return; }
                    if (completed.Status == AsyncOperationStatus.Succeeded)
                    {
                        record.Scene = completed.Result.Scene;
                        var unload = Addressables.UnloadSceneAsync(completed, false);
                        if (unload.IsDone) FinishUnload(record, unload);
                        else unload.Completed += result => FinishUnload(record, result);
                    }
                    else { Addressables.Release(completed); Remove(record); }
                }
                catch (Exception exception)
                {
                    log.Error(exception.ToString());
                    try
                    {
                        if (completed.IsValid())
                        {
                            if (completed.Status == AsyncOperationStatus.Succeeded) record.Scene = completed.Result.Scene;
                            else Addressables.Release(completed);
                        }
                    }
                    catch (Exception cleanupError) { log.Error(cleanupError.ToString()); }
                    DrainNativeFallback(record, record.Scene);
                }
            }
            if (handle.IsDone) Release(handle);
            else handle.Completed += Release;
        }

        private void Remove(SceneRecord record)
        {
            nativePending.Remove(record);
            if (records.TryGetValue(record.Address, out var existing) && existing == record) records.Remove(record.Address);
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
            SceneManager.sceneUnloaded -= OnNativeUnloaded;
            Lifecycle = null;
            foreach (var record in new List<SceneRecord>(records.Values))
                if (!record.Unloading) Abandon(record);
        }

        private sealed class SceneRecord
        {
            internal readonly string Address;
            internal readonly ResourceScope Scope;
            internal DynValue Token;
            internal AsyncOperationHandle<SceneInstance> Load;
            internal Scene Scene;
            internal bool Ready;
            internal bool Unloading;
            internal SceneRecord(string address, ResourceScope scope)
            {
                Address = address;
                Scope = scope;
            }
        }
    }
}
