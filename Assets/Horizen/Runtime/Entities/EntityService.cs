using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Horizen.Assets;
using Horizen.Networking;
using Unity.Netcode;
using Horizen.Core;
using Horizen.Events;
using Horizen.Lifetimes;
using MoonSharp.Interpreter;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Horizen.Entities
{
    /// <summary>Owns Lua-visible entities and dispatches their script lifecycle on the engine thread.</summary>
    public sealed class EntityService : IDisposable
    {
        private readonly Script script;
        private readonly ResourceScope root;
        private readonly IGameLog log;
        private readonly Action<ResourceScope, DynValue, DynValue[]> invoke;
        private readonly Dictionary<long, EntityRecord> records = new Dictionary<long, EntityRecord>();
        private readonly Dictionary<EntityId, EntityRecord> objects = new Dictionary<EntityId, EntityRecord>();
        private readonly ConditionalWeakTable<Table, EntityRecord> handles = new ConditionalWeakTable<Table, EntityRecord>();
        private readonly ConditionalWeakTable<Table, ScriptReference> scripts = new ConditionalWeakTable<Table, ScriptReference>();
        private readonly Queue<Notification> notifications = new Queue<Notification>();
        private long nextId;
        private bool disposed;
        private readonly Func<ResourceScope> currentScope;
        internal ResourceScope CallbackScope => currentScope() ?? root;
        private bool overflow;
        private Func<Scene, ResourceScope> sceneScope;
        private Func<ResourceScope, Scene> scopeScene;

        internal void ConfigureScenes(Func<Scene, ResourceScope> sceneScope, Func<ResourceScope, Scene> scopeScene)
        {
            this.sceneScope = sceneScope;
            this.scopeScene = scopeScene;
        }

        public LuaEventBus Events { get; }
        internal int LiveCount
        {
            get
            {
                var count = 0;
                foreach (var record in records.Values) if (record.Alive) count++;
                return count;
            }
        }

        public EntityService(Script script, ResourceScope root, IGameLog log, Action<ResourceScope, DynValue, DynValue[]> invoke, Func<ResourceScope> currentScope)
        {
            this.script = script;
            this.root = root;
            this.log = log;
            this.invoke = invoke;
            this.currentScope = currentScope;
            Events = new LuaEventBus(script, invoke);
        }

        internal ResourceScope CreationScope(ResourceScope scope)
        {
            return scope == root ? sceneScope?.Invoke(SceneManager.GetActiveScene()) ?? root : scope;
        }

        internal EntityRecord Create(string name, ResourceScope scope, bool active, bool publish = true)
        {
            ExecutionPolicy.RequireAllocation(scope);
            var gameObject = new GameObject(name);
            gameObject.SetActive(active);
            try { return Register(gameObject, scope, true, publish: publish); }
            catch { DestroyObject(gameObject); throw; }
        }

        internal EntityRecord Register(GameObject gameObject, ResourceScope scope, bool owned, AssetLease lease = null, bool publish = true)
        {
            if (disposed) throw new ObjectDisposedException(nameof(EntityService));
            if (gameObject == null || gameObject.GetComponentInParent<EngineRuntime>(true) != null || !gameObject.scene.IsValid())
                throw new ScriptRuntimeException("Cannot register this object as a game entity.");
            if ((gameObject.GetComponentInParent<NetworkManager>(true) != null || gameObject.GetComponentInParent<NetworkShutdownCleanup>(true) != null)) throw new ScriptRuntimeException("NetworkManager is not a Lua entity.");
            if (owned) NetworkAuthority.RequireLocalHierarchy(gameObject);
            var network = NetworkAuthority.Find(gameObject);
            if (network != null && !network.IsSpawned) throw new ScriptRuntimeException("Network object is not spawned.");
            if (objects.TryGetValue(gameObject.GetEntityId(), out var existing))
            {
                if (!existing.Alive || existing.PendingPublication) throw new ScriptRuntimeException("Entity is being constructed or destroyed.");
                if (owned || lease != null) throw new ScriptRuntimeException("Object is already registered.");
                return existing;
            }
            if (records.Count >= 16384) throw new ScriptRuntimeException("Entity capacity exceeded.");
            // A scene-scoped root is placed in its intended scene even if another scene is active.
            var intended = scopeScene?.Invoke(scope) ?? default;
            if (owned && intended.IsValid() && intended != gameObject.scene)
            {
                if (gameObject.transform.parent != null) throw new ScriptRuntimeException("Cannot move a non-root entity to a scene.");
                SceneManager.MoveGameObjectToScene(gameObject, intended);
            }
            var sceneOwner = sceneScope?.Invoke(gameObject.scene);
            if (scope == root && sceneOwner != null) scope = sceneOwner;
            var child = owned ? scope.CreateChild("entity:" + gameObject.name) : scope.CreateObservationScope("entity:" + gameObject.name);
            var record = new EntityRecord(++nextId, gameObject, child, owned) { PendingPublication = !publish };
            try
            {
                record.Lease = lease;
                lease?.TransferTo(child);
                if (lease != null && lease.Type == "instance") lease.EntityOwnedInstance = true;
                var relay = gameObject.GetComponent<EntityRelay>();
                if (relay != null && relay.Owner != null) throw new ScriptRuntimeException("Object belongs to another entity registry.");
                record.Relay = relay != null ? relay : gameObject.AddComponent<EntityRelay>();
                record.Relay.Owner = this;
                record.Relay.EntityId = record.Id;
                record.Handle = DynValue.NewTable(new Table(script));
                record.Handle.Table.Set("id", DynValue.NewNumber(record.Id));
                handles.Add(record.Handle.Table, record);
                record.Registration = owned ? scope.Track(new ScopeAction(() => RequestDestroy(record, true))) : scope.TrackDependency(new ScopeAction(() => RequestDestroy(record, false)));
                if (sceneOwner != null && !scope.IsWithin(sceneOwner))
                    record.SceneRegistration = sceneOwner.TrackDependency(new ScopeAction(() => RequestDestroy(record, record.Owned)));
                records.Add(record.Id, record);
                objects.Add(gameObject.GetEntityId(), record);
                EntityBindings.PopulateHandle(this, record, script);
                return record;
            }
            catch
            {
                record.Registration?.Dispose();
                record.SceneRegistration?.Dispose();
                records.Remove(record.Id);
                objects.Remove(record.NativeId);
                if (record.Relay != null && record.Relay.Owner == this) { record.Relay.Owner = null; DestroyObject(record.Relay); }
                child.Dispose();
                throw;
            }
        }

        internal EntityRecord Resolve(DynValue value, bool requireAlive = true)
        {
            if (value.Type != DataType.Table || !handles.TryGetValue(value.Table, out var record))
                throw new ScriptRuntimeException("Expected a Horizen entity handle.");
            if (requireAlive && !record.Alive) throw new ScriptRuntimeException("Entity is no longer alive.");
            return record;
        }

        internal bool TryGetRegistered(GameObject target, out EntityRecord record)
        {
            record = null;
            return target != null && objects.TryGetValue(target.GetEntityId(), out record) && record.Object == target && record.Alive;
        }

        internal DynValue Wrap(GameObject value)
        {
            if (value == null || value.GetComponentInParent<EngineRuntime>(true) != null || value.GetComponentInParent<NetworkManager>(true) != null || value.GetComponentInParent<NetworkShutdownCleanup>(true) != null) return DynValue.Nil;
            var network = NetworkAuthority.Find(value);
            if (network != null && !network.IsSpawned) return DynValue.Nil;
            if (objects.TryGetValue(value.GetEntityId(), out var record)) return record.Alive && !record.PendingPublication ? record.Handle : DynValue.Nil;
            for (var parent = value.transform.parent; parent != null; parent = parent.parent)
                if (objects.TryGetValue(parent.gameObject.GetEntityId(), out var ancestor) && ancestor.PendingPublication) return DynValue.Nil;
            var relay = value.GetComponent<EntityRelay>();
            if (relay != null && relay.Owner != null && relay.Owner != this) return DynValue.Nil;
            return Register(value, root, false).Handle;
        }

        internal DynValue Find(long id) => records.TryGetValue(id, out var record) && record.Alive && !record.PendingPublication ? record.Handle : DynValue.Nil;

        internal DynValue FindByName(string name)
        {
            foreach (var record in records.Values)
                if (record.Alive && !record.PendingPublication && record.Object.name == name) return record.Handle;
            return Wrap(GameObject.Find(name));
        }

        /// <summary>Enumerates live registered roots for engine-owned discovery without creating Lua handles.</summary>
        internal IEnumerable<GameObject> RegisteredObjects()
        {
            foreach (var record in records.Values)
                if (record.Alive && !record.PendingPublication) yield return record.Object;
        }

        internal DynValue All()
        {
            var table = new Table(script);
            var index = 0;
            foreach (var record in records.Values) if (record.Alive && !record.PendingPublication) table.Set(++index, record.Handle);
            return DynValue.NewTable(table);
        }

        internal DynValue Attach(EntityRecord record, string module, DynValue definition, DynValue config)
        {
            ExecutionPolicy.RequireMutation(record.Scope);
            if (NetworkAuthority.IsRecipeSimulation(record.Object)) throw new ScriptRuntimeException("Recipe simulations cannot attach direct Lua entity scripts.");
            if (record.Scripts.Count >= 128) throw new ScriptRuntimeException("Too many scripts on entity.");
            var table = LuaValues.Table(definition);
            if (!config.IsNil()) LuaValues.Table(config);
            var scope = record.Scope.CreateChild("script:" + module);
            try
            {
                var component = new LuaComponent(script, module, table, record.Handle, config.IsNil() ? DynValue.NewTable(new Table(script)) : config, scope);
                var token = DynValue.NewTable(new Table(script));
                token.Table.Set("module", DynValue.NewString(module));
                scripts.Add(token.Table, new ScriptReference(record, component));
                record.Scripts.Add(component);
                return token;
            }
            catch { scope.Dispose(); throw; }
        }

        internal LuaComponent ResolveScript(DynValue value, EntityRecord record = null)
        {
            if (value.Type != DataType.Table || !scripts.TryGetValue(value.Table, out var reference) || (record != null && reference.Entity != record))
                throw new ScriptRuntimeException("Expected a Lua component handle belonging to this entity.");
            if (!reference.Entity.Alive || reference.Component.Removed) throw new ScriptRuntimeException("Lua component is no longer attached.");
            return reference.Component;
        }

        internal void InvalidateNetworkEntities()
        {
            foreach (var record in new List<EntityRecord>(records.Values))
                if (record.NetworkBound) RequestDestroy(record, false);
        }

        internal void DestroyLocal(EntityRecord record)
        {
            if (!record.Alive) return;
            if (!record.Owned) throw new ScriptRuntimeException("Borrowed entity cannot be destroyed through the local lifecycle.");
            NetworkAuthority.RequireScriptMutation(record);
            RequireHierarchyOwnership(record);
            RequestDestroy(record);
        }

        /// <summary>Rejects restricted operations whose effects would cross registered descendant ownership.</summary>
        internal void RequireHierarchyOwnership(EntityRecord record)
        {
            if (!ExecutionPolicy.Restricted) return;
            foreach (var child in records.Values)
                if (child != record && child.Alive && child.Object.transform.IsChildOf(record.Object.transform))
                    ExecutionPolicy.RequireMutation(child.Scope);
        }

        internal void RequestDestroy(EntityRecord record, bool destroyNative = true)
        {
            if (record.Object != null && (NetworkAuthority.IsNetworked(record.Object) || record.Object.GetComponentInChildren<NetworkObject>(true) != null || record.Object.GetComponentInChildren<Opsive.Shared.Networking.INetworkInfo>(true) != null)) destroyNative = false;
            if (record.PendingDestroy)
            {
                record.DestroyNative |= destroyNative;
                return;
            }
            record.PendingDestroy = true;
            record.DestroyNative = destroyNative;
            // Invalidate tracked descendants before deactivation, without recursive traversal.
            if (destroyNative && record.Object != null)
            {
                var descendants = new List<EntityRecord>();
                foreach (var child in records.Values)
                {
                    if (child == record || child.Object == null || !child.Object.transform.IsChildOf(record.Object.transform)) continue;
                    child.PendingDestroy = true;
                    child.DestroyNative = true;
                    descendants.Add(child);
                }
                if (record.Object.activeSelf) record.Object.SetActive(false);
                foreach (var child in descendants) CloseScope(child.Scope);
            }
            CloseScope(record.Scope);
        }

        internal void RemoveScript(LuaComponent component)
        {
            ExecutionPolicy.RequireOwnership(component.Scope);
            component.Removed = true;
            CloseScope(component.Scope);
        }

        private void CloseScope(ResourceScope scope)
        {
            try { scope.Dispose(); }
            catch (Exception exception) { log.Error(exception.ToString()); }
        }

        internal void NotifyDestroyed(long id)
        {
            if (records.TryGetValue(id, out var record)) RequestDestroy(record, false);
        }

        internal void NotifyPhysics(long id, string name, GameObject other, Vector3 velocity, Vector3 point, bool hasPoint)
        {
            if (disposed || !records.TryGetValue(id, out var record) || !record.Alive || record.PendingPublication || record.Scripts.Count == 0) return;
            Enqueue(new Notification(record, name, other, velocity, point, hasPoint, null));
        }

        internal void NotifyAnimation(long id, string value)
        {
            if (!disposed && records.TryGetValue(id, out var record) && record.Alive && !record.PendingPublication && record.Scripts.Count != 0)
                Enqueue(new Notification(record, "onAnimationEvent", null, Vector3.zero, Vector3.zero, false, value ?? ""));
        }

        private void Enqueue(Notification notification)
        {
            if (notifications.Count >= 2048) { overflow = true; return; }
            notifications.Enqueue(notification);
        }

        /// <summary>Reconciles lifecycle and invokes only callbacks for the requested Unity phase.</summary>
        public void Dispatch(string phase, DynValue[] arguments)
        {
            if (disposed) return;
            if (overflow) throw new InvalidOperationException("Entity notification queue capacity exceeded.");
            var snapshot = new List<EntityRecord>(records.Values);
            snapshot.Sort((left, right) => left.Id.CompareTo(right.Id));
            foreach (var record in snapshot)
            {
                if (!record.Alive) { if (!record.PendingDestroy) RequestDestroy(record, record.Owned); FinalizeRecord(record, false); continue; }
                if (record.PendingPublication) continue;
                foreach (var component in record.Scripts.ToArray()) Reconcile(record, component);
                record.Scripts.RemoveAll(component => component.Removed && component.Scope.IsDisposed);
            }
            if (phase == "update")
            {
                var count = notifications.Count;
                for (var i = 0; i < count; i++) DispatchNotification(notifications.Dequeue());
                Events.Dispatch();
            }
            foreach (var record in snapshot)
            {
                if (!record.Alive || record.PendingPublication || !record.Object.activeInHierarchy) continue;
                foreach (var component in record.Scripts.ToArray())
                    if (record.Alive && component.Active && component.Enabled && !component.Removed)
                        component.Call(invoke, phase, arguments);
            }
        }

        private void Reconcile(EntityRecord record, LuaComponent component)
        {
            if (component.Removed || !component.Scope.CanExecuteScript) { FinalizeScript(component, false); return; }
            if (!record.Alive) return;
            if (!component.Awakened)
            {
                component.Awakened = true;
                component.Call(invoke, "awake");
            }
            if (!record.Alive || component.Removed || component.Scope.IsDisposed) return;
            var active = component.Enabled && record.Object.activeInHierarchy;
            if (active != component.Active)
            {
                component.Active = active;
                component.Call(invoke, active ? "onEnable" : "onDisable");
            }
            if (component.Active && !component.Started && record.Alive && component.Enabled && !component.Removed)
            {
                component.Started = true;
                component.Call(invoke, "start");
            }
        }

        private void DispatchNotification(Notification notification)
        {
            var record = notification.Entity;
            if (!record.Alive || !record.Object.activeInHierarchy) return;
            var other = Wrap(notification.Other);
            var payload = new Table(script);
            payload.Set("other", other);
            payload.Set("relativeVelocity", LuaValues.Vector(script, notification.Velocity));
            payload.Set("point", notification.HasPoint ? LuaValues.Vector(script, notification.Point) : DynValue.Nil);
            foreach (var component in record.Scripts.ToArray())
            {
                if (!record.Alive || !component.Active || !component.Enabled || component.Removed) continue;
                if (notification.Name == "onAnimationEvent") component.Call(invoke, notification.Name, DynValue.NewString(notification.Value));
                else if (notification.Name.StartsWith("onTrigger", StringComparison.Ordinal)) component.Call(invoke, notification.Name, other);
                else component.Call(invoke, notification.Name, DynValue.NewTable(payload));
            }
        }

        private void FinalizeScript(LuaComponent component, bool suppress)
        {
            component.Removed = true;
            try
            {
                if (component.Active) { component.Active = false; component.Call(invoke, "onDisable"); }
            }
            catch (Exception exception) { if (!suppress) log.Error(exception.ToString()); else log.Warning(exception.Message); }
            try { if (component.Awakened) { component.Awakened = false; component.Call(invoke, "onDestroy"); } }
            catch (Exception exception) { log.Error(exception.ToString()); }
            finally { try { component.Scope.Dispose(); } catch (Exception exception) { log.Error(exception.ToString()); } }
        }

        private void FinalizeRecord(EntityRecord record, bool suppress)
        {
            foreach (var component in record.Scripts.ToArray()) FinalizeScript(component, suppress);
            record.Scripts.Clear();
            record.Registration?.Dispose();
            record.SceneRegistration?.Dispose();
            records.Remove(record.Id);
            // Unity destroyed objects retain instance IDs, but use reference identity rather than dereferencing them.
            objects.Remove(record.NativeId);
            record.ComponentHandles.Clear();
            if (record.Relay != null) { record.Relay.Owner = null; if (!record.DestroyNative) DestroyObject(record.Relay); }
            try { record.Scope.Dispose(); }
            catch (Exception exception) { log.Error(exception.ToString()); }
            if (record.DestroyNative && record.Lease == null && record.Object != null) DestroyObject(record.Object);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (var record in new List<EntityRecord>(records.Values)) RequestDestroy(record, record.Owned);
            foreach (var record in new List<EntityRecord>(records.Values)) FinalizeRecord(record, true);
            Events.Dispose();
            notifications.Clear();
        }

        internal static void DestroyObject(Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Object.Destroy(value); else Object.DestroyImmediate(value);
        }

        private sealed class ScopeAction : IDisposable
        {
            private Action action;
            internal ScopeAction(Action action) => this.action = action;
            public void Dispose() { var callback = action; action = null; callback?.Invoke(); }
        }

        private sealed class ScriptReference
        {
            internal readonly EntityRecord Entity;
            internal readonly LuaComponent Component;
            internal ScriptReference(EntityRecord entity, LuaComponent component) { Entity = entity; Component = component; }
        }

        private sealed class Notification
        {
            internal readonly EntityRecord Entity;
            internal readonly string Name;
            internal readonly GameObject Other;
            internal readonly Vector3 Velocity;
            internal readonly Vector3 Point;
            internal readonly bool HasPoint;
            internal readonly string Value;
            internal Notification(EntityRecord entity, string name, GameObject other, Vector3 velocity, Vector3 point, bool hasPoint, string value)
            { Entity = entity; Name = name; Other = other; Velocity = velocity; Point = point; HasPoint = hasPoint; Value = value; }
        }
    }
}
