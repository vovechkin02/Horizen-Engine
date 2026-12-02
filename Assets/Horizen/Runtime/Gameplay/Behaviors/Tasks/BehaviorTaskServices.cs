using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Assets;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Networking;
using Horizen.Persistence;
using Horizen.Presentation;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Unity.Behavior;
using UnityEngine;
using Status = Unity.Behavior.Node.Status;
using Object = UnityEngine.Object;

namespace Horizen.Gameplay.Behaviors.Tasks
{
    /// <summary>Bridges native task nodes to engine-owned services. Mutations that can end a graph are deferred.</summary>
    internal sealed class BehaviorTaskServices : IDisposable
    {
        internal sealed class Request
        {
            internal bool Done;
            internal bool Cancelled;
            internal Status Result = Status.Failure;
            internal Func<Status> Execute;
        }

        private readonly EntityService entities;
        private readonly AssetService assets;
        private readonly PersistenceService persistence;
        private readonly PresentationService presentation;
        private readonly Queue<Request> pending = new Queue<Request>();
        private readonly Dictionary<(EntityId, string), AssetAssignment> assignments = new Dictionary<(EntityId, string), AssetAssignment>();
        private bool disposed;

        internal BehaviorTaskServices(EntityService entities, AssetService assets, PersistenceService persistence, PresentationService presentation)
        {
            this.entities = entities;
            this.assets = assets;
            this.persistence = persistence;
            this.presentation = presentation;
        }

        internal EntityRecord Record(GameObject target, bool mutation = false)
        {
            if (!entities.TryGetRegistered(target, out var record)) throw new InvalidOperationException("A live registered entity root is required.");
            if (mutation) NetworkAuthority.RequireLocalHierarchy(target);
            return record;
        }

        internal Status Defer(CoreTaskNode node, Func<Status> execute)
        {
            if (node.Deferred != null) return node.Deferred.Done ? node.Deferred.Result : Status.Running;
            if (disposed || pending.Count >= 256) return Status.Failure;
            var relay = node.Relay;
            var request = new Request { Execute = () => relay != null && relay.CanExecute ? execute() : Status.Failure };
            node.Deferred = request;
            pending.Enqueue(request);
            return Status.Running;
        }

        internal void Poll()
        {
            var count = pending.Count;
            for (var i = 0; i < count; i++)
            {
                var request = pending.Dequeue();
                try
                {
                    if (!request.Cancelled && !disposed) request.Result = request.Execute();
                }
                catch (Exception ex) { Debug.LogWarning("Horizen deferred task: " + ex.Message); }
                finally { request.Execute = null; request.Done = true; }
            }
        }

        internal Status DestroyEntity(CoreTaskNode node)
        {
            if (node.Deferred != null) return node.Deferred.Done ? node.Deferred.Result : Status.Running;
            var record = Record(node.Target(true), true);
            // DestroyImmediate is deliberately deferred just like the normal entity API in a player.
            if (!record.Owned) return Status.Failure;
            return Defer(node, () =>
            {
                if (!record.Alive) return Status.Failure;
                entities.DestroyLocal(record);
                return Status.Success;
            });
        }

        internal Status Activate(CoreTaskNode node)
        {
            if (node.Deferred != null) return node.Deferred.Done ? node.Deferred.Result : Status.Running;
            var record = Record(node.Target(true), true);
            var active = node.Arg<bool>(1);
            return Defer(node, () =>
            {
                if (!record.Alive) return Status.Failure;
                NetworkAuthority.RequireLocalHierarchy(record.Object);
                record.Object.SetActive(active);
                return Status.Success;
            });
        }

        internal Status Parent(CoreTaskNode node)
        {
            if (node.Deferred != null) return node.Deferred.Done ? node.Deferred.Result : Status.Running;
            var record = Record(node.Target(true), true);
            var parent = node.Arg<GameObject>(1);
            var parentRecord = parent == null ? null : Record(parent, true);
            if (parent != null && (parent.GetComponentInParent<Opsive.UltimateCharacterController.Character.UltimateCharacterLocomotion>(true) != null || parent.GetComponentInChildren<Opsive.UltimateCharacterController.Character.UltimateCharacterLocomotion>(true) != null)) return Status.Failure;
            var world = node.Arg<bool>(2);
            return Defer(node, () =>
            {
                if (!record.Alive || parentRecord != null && !parentRecord.Alive) return Status.Failure;
                NetworkAuthority.RequireLocalHierarchy(record.Object);
                EntityBindings.Parent(entities, record, parentRecord?.Handle ?? DynValue.Nil, world);
                return Status.Success;
            });
        }

        internal Status Spawn(CoreTaskNode node)
        {
            if (node.AssetRequest == null)
            {
                var address = node.Arg<string>(0);
                node.Point = node.Arg<Vector3>(1);
                node.AssetRotation = node.Arg<Quaternion>(2);
                node.AssetScope = node.Relay.LuaScope.CreateChild("behavior-spawn");
                node.AssetRequest = assets.Instantiate(address, node.AssetScope);
                return Status.Running;
            }
            if (!node.AssetRequest.IsDone) return Status.Running;
            if (node.AssetRequest.Error != null) return Status.Failure;
            var lease = assets.Resolve(node.AssetRequest.Result);
            var actor = Record(node.Actor, true);
            var native = (GameObject)lease.Value;
            var record = entities.Register(native, actor.Scope, true, lease);
            try
            {
                native.transform.SetPositionAndRotation(node.Point, node.AssetRotation);
                return node.Store(native);
            }
            catch { entities.RequestDestroy(record); throw; }
        }

        internal Status LoadAsset(CoreTaskNode node, string type, string operation)
        {
            if (node.AssetRequest == null)
            {
                var target = Record(node.Target(true), true);
                node.Subject = target.Object;
                node.AssetScope = node.Relay.LuaScope.CreateChild("behavior-asset");
                node.AssetRequest = assets.Load(node.Arg<string>(1), type, node.AssetScope);
                // Freeze any extra operands during asynchronous load.
                if (operation == "oneShot") node.Deadline = node.Arg<float>(2);
                if (operation == "material") node.Cursor = node.Arg<int>(2);
                return Status.Running;
            }
            if (!node.AssetRequest.IsDone) return Status.Running;
            if (node.AssetRequest.Error != null || node.Subject == null || node.Target(true) != node.Subject) return Status.Failure;
            var entity = Record(node.Subject, true);
            var lease = assets.Resolve(node.AssetRequest.Result);
            switch (operation)
            {
                case "oneShot":
                    var audio = node.Component<AudioSource>(true);
                    if (node.Deadline < 0 || node.Deadline > 1) return Status.Failure;
                    // The source may keep playing after the node/agent ends. The existing deduplicated world lease protects playback.
                    assets.RetainWorldAsset(lease);
                    audio.PlayOneShot((AudioClip)lease.Value, node.Deadline);
                    return Status.Success;
                case "clip":
                    var source = node.Component<AudioSource>(true);
                    Assign(entity, source, "clip", lease, () => source.clip, value => source.clip = (AudioClip)value);
                    return Status.Success;
                case "cookie":
                    var light = node.Component<Light>(true);
                    Assign(entity, light, "cookie", lease, () => light.cookie, value => light.cookie = (Texture)value);
                    return Status.Success;
                case "material":
                    var renderer = node.Component<Renderer>(true);
                    var slot = node.Cursor;
                    if (slot < 0 || slot >= renderer.sharedMaterials.Length) return Status.Failure;
                    // Do not replace an active Graphics.bindMaterial binding. Use the same presentation registry.
                    return presentation.SetBehaviorMaterial(entity, renderer, slot, lease) ? Status.Success : Status.Failure;
                default: return Status.Failure;
            }
        }

        private void Assign(EntityRecord entity, Component component, string name, AssetLease lease, Func<Object> get, Action<Object> set)
        {
            var key = (component.GetEntityId(), name);
            assignments.TryGetValue(key, out var previous);
            if (previous == null && assignments.Count >= 256) throw new InvalidOperationException("Behavior asset binding capacity exceeded.");
            var original = get();
            // Replacing our own binding retains its original value, not the previously loaded asset.
            var baseline = previous != null && original == previous.Value ? previous.Original : original;
            var binding = new AssetAssignment(this, key, entity.Scope.CreateChild("behavior-binding:" + name), component, baseline, (Object)lease.Value, get, set);
            try
            {
                lease.TransferTo(binding.Scope);
                binding.Scope.Track(binding);
                set(binding.Value);
                assignments[key] = binding;
                if (previous != null) { previous.Restore = false; previous.Scope.Dispose(); }
            }
            catch { binding.Scope.Dispose(); throw; }
        }

        internal Status Preferences(CoreTaskNode node, string action, Type type)
        {
            if (action == "clear") { persistence.BehaviorPreferencesClear(); return Status.Success; }
            if (action == "save") { persistence.BehaviorPreferencesFlush(); return Status.Success; }
            var key = node.Arg<string>(0);
            if (action == "delete") { persistence.BehaviorPreferencesDelete(key); return Status.Success; }
            var value = persistence.BehaviorPreferencesGet(key);
            if (action == "has") return value.IsNil() ? Status.Failure : Status.Success;
            var values = node.Relay.LuaRegistry.Values;
            if (action == "get") return node.Store(value.IsNil() ? node.Arguments[1].ObjectValue : values.Convert(type, value));
            persistence.BehaviorPreferencesSet(key, values.Lua(node.Arguments[1].ObjectValue));
            return Status.Success;
        }

        internal Status Field(CoreTaskNode node, string action)
        {
            var record = Record(node.Target(action == "set"), action == "set");
            var module = node.Arg<string>(1);
            var field = node.Arg<string>(2);
            if (field == "entity" || field == "config" || string.IsNullOrWhiteSpace(field)) return Status.Failure;
            var matches = record.Scripts.Where(s => !s.Removed && !s.Scope.IsDisposed && s.Module == module).Take(2).ToArray();
            if (matches.Length != 1 || matches[0].Self.Table.MetaTable != null) return Status.Failure;
            var state = matches[0].Self.Table;
            var value = state.Get(field);
            if (value.IsNil() || value.Type == DataType.Function || value.Type == DataType.ClrFunction) return Status.Failure;
            var converter = node.Relay.LuaRegistry.Values;
            var type = action == "get" ? node.Output.Type : node.Arguments[3].Type;
            var actual = converter.Convert(type, value);
            if (action == "get") return node.Store(actual);
            if (action == "compare") return CoreTaskCatalog.CompareValue(actual, node.Arguments[3].ObjectValue, node.Arg<string>(4)) ? Status.Success : Status.Failure;
            state.Set(field, converter.Lua(node.Arguments[3].ObjectValue, type));
            return Status.Success;
        }

        internal void EmitMessage(EntityRecord entity, string name, string payload)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 96 || payload.Length > 4096) throw new ArgumentException("Invalid message.");
            entities.Events.Emit(entity.Id + ":message." + name, DynValue.NewString(payload));
        }

        internal Status SetTimeScale(CoreTaskNode node)
        {
            presentation.SetBehaviorTimeScale(node.Arg<float>(0));
            return Status.Success;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            pending.Clear();
            foreach (var assignment in assignments.Values.ToArray()) assignment.Scope.Dispose();
            assignments.Clear();
        }

        private sealed class AssetAssignment : IDisposable
        {
            private readonly BehaviorTaskServices owner;
            private readonly (EntityId, string) key;
            private readonly Component component;
            private readonly Func<Object> get;
            private readonly Action<Object> set;
            internal readonly ResourceScope Scope;
            internal readonly Object Original, Value;
            internal bool Restore = true;
            internal AssetAssignment(BehaviorTaskServices owner, (EntityId, string) key, ResourceScope scope, Component component, Object original, Object value, Func<Object> get, Action<Object> set)
            {
                this.owner = owner; this.key = key; Scope = scope; this.component = component; Original = original; Value = value; this.get = get; this.set = set;
            }
            public void Dispose()
            {
                if (owner.assignments.TryGetValue(key, out var current) && current == this) owner.assignments.Remove(key);
                if (Restore && component != null && get() == Value) set(Original);
            }
        }
    }
}
