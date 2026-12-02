using System;
using System.Collections.Generic;
using Horizen.Assets;
using Horizen.Characters.Control;
using Horizen.Characters.Inventory;
using Horizen.Characters.Presentation;
using Horizen.Entities;
using Horizen.Gameplay.Cameras;
using UnityEngine.InputSystem;
using NativeEvents = Opsive.Shared.Events.EventHandler;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Horizen.Characters
{
    /// <summary>Transactional Addressable character creation and identity registry.</summary>
    public sealed partial class CharacterService
    {
        private readonly Script script;
        private readonly EntityService entities;
        private readonly AssetService assets;
        private readonly LuaScheduler scheduler;
        private readonly Dictionary<string, Record> records = new Dictionary<string, Record>(StringComparer.Ordinal);
        private readonly Dictionary<long, Record> byEntity = new Dictionary<long, Record>();
        private readonly HashSet<string> reserved = new HashSet<string>(StringComparer.Ordinal);

        internal CharacterService(Script script, EntityService entities, AssetService assets, LuaScheduler scheduler)
        {
            this.script = script;
            this.entities = entities;
            this.assets = assets;
            this.scheduler = scheduler;
        }

        /// <summary>Creates a character from individually resolved assets or an Addressable template.</summary>
        internal LuaOperation Create(CharacterDefinition definition, string template, ResourceScope owner, bool notify = true, Horizen.Networking.Characters.ServerRecipePermit permit = null)
        {
            permit?.Require(owner);
            owner = entities.CreationScope(owner);
            var staging = owner.CreateChild("character-construction");
            var loads = new Dictionary<(string Address, string Type), LuaOperation>();
            LuaOperation templateLoad = null;
            EntityRecord entity = null;
            string reservation = null;
            var prepared = false;
            var committed = false;
            void Load(string address, string type)
            {
                if (!string.IsNullOrEmpty(address) && !loads.ContainsKey((address, type)))
                    loads.Add((address, type), assets.Load(address, type, staging));
            }
            Object Resolve(string address, string type) => (Object)assets.Resolve(loads[(address, type)].Result).Value;
            try
            {
                if (template != null) templateLoad = assets.Load(template, "characterTemplate", staging);
                return scheduler.CreateOperation(staging, operation =>
                {
                    if (!prepared)
                    {
                        if (templateLoad != null)
                        {
                            if (!Ready(templateLoad)) return;
                            definition = ((CharacterTemplate)assets.Resolve(templateLoad.Result).Value).CopyDefinition();
                        }
                        definition.Validate();
                        CharacterAssembler.ValidatePerspective(definition);
                        reservation = Reserve(definition.id);
                        foreach (var model in definition.ModelList()) { Load(model.model, "prefab"); Load(model.animator, "animatorController"); }
                        foreach (var arm in definition.arms) { Load(arm.model, "prefab"); Load(arm.animator, "animatorController"); }
                        Load(definition.input, "inputActions");
                        Load(definition.colliderMaterial, "physicsMaterial");
                        Load(definition.invisibleMaterial, "material");
                        Load(definition.movingPreset, "statePreset");
                        Load(definition.moveTowardsPreset, "statePreset");
                        Load(definition.itemCollection, "itemCollection");
                        Load(definition.itemSetRule, "itemSetRule");
                        prepared = true;
                    }
                    foreach (var load in loads.Values) if (!Ready(load)) return;
                    if (permit != null) permit.Require(owner);
                    else if (!notify && Horizen.Networking.NetworkAuthority.SessionActive) throw new InvalidOperationException("Recipe construction requires an offline world.");
                    entity = entities.Create(definition.name, owner, false, publish: notify);
                    if (permit != null) entity.Object.AddComponent<Horizen.Networking.Characters.RecipeSimulationBoundary>();
                    InputActionAsset inputClone = null;
                    Object ResolveCharacterAsset(string address, string type)
                    {
                        var asset = Resolve(address, type);
                        if (type != "inputActions" || definition.controller != "player") return asset;
                        if (inputClone == null)
                        {
                            inputClone = Object.Instantiate((InputActionAsset)asset);
                            entity.Scope.Track(new Registration(() => EntityService.DestroyObject(inputClone)));
                        }
                        return inputClone;
                    }
                    GameObject[] constructionModels = null;
                    var locomotion = CharacterAssembler.Build(entity.Object, definition, ResolveCharacterAsset, models => constructionModels = models);
                    foreach (var pair in loads)
                    {
                        var lease = assets.Resolve(pair.Value.Result);
                        // Native item drops can retain definitions and prefab references after the character is destroyed.
                        if (pair.Key.Type == "itemCollection") assets.RetainWorldAsset(lease);
                        else lease.TransferTo(entity.Scope);
                    }
                    operation.RequireCommit();
                    var result = Publish(entity, locomotion, reservation, definition.controller, definition, notify: notify, constructionModels: constructionModels);
                    committed = true;
                    operation.Complete(result);
                }, Cleanup);
            }
            catch { Cleanup(); throw; }
            void Cleanup()
            {
                if (reservation != null) reserved.Remove(reservation);
                try { if (!committed && entity != null) entities.RequestDestroy(entity); }
                finally { staging.Dispose(); }
            }
        }

        /// <summary>Clones a complete character prefab, retaining its Addressable asset lease.</summary>
        internal LuaOperation Spawn(string address, SpawnOptions options, ResourceScope owner, bool notify = true)
        {
            owner = entities.CreationScope(owner);
            var staging = owner.CreateChild("character-spawn");
            EntityRecord entity = null;
            GameObject clone = null;
            string reservation = null;
            var committed = false;
            try
            {
                reservation = Reserve(options.Id);
                var load = assets.Load(address, "prefab", staging);
                return scheduler.CreateOperation(staging, operation =>
                {
                    if (!Ready(load)) return;
                    var lease = assets.Resolve(load.Result);
                    if (!notify && Horizen.Networking.NetworkAuthority.SessionActive) throw new InvalidOperationException("Recipe construction requires an offline world.");
                    var prefab = lease.Value as GameObject;
                    Horizen.Networking.NetworkAuthority.RequireLocalHierarchy(prefab);
                    if (prefab == null || prefab.GetComponent<UltimateCharacterLocomotion>() == null)
                        throw new ArgumentException("Address does not reference a complete UCC character prefab.");
                    // Instantiate below an inactive temporary parent so no Awake/OnEnable runs before validation and placement.
                    var parent = new GameObject("Horizen Character Staging");
                    parent.SetActive(false);
                    try
                    {
                        clone = Object.Instantiate(prefab, parent.transform, false);
                        clone.SetActive(false);
                        clone.transform.SetParent(null, false);
                    }
                    finally { EntityService.DestroyObject(parent); }
                    clone.name = options.Name ?? prefab.name;
                    clone.transform.SetPositionAndRotation(options.Position ?? prefab.transform.position, options.Rotation ?? prefab.transform.rotation);
                    entity = entities.Register(clone, owner, true, publish: notify);
                    lease.TransferTo(entity.Scope);
                    clone.SetActive(options.Active ?? prefab.activeSelf);
                    operation.RequireCommit();
                    var result = Publish(entity, clone.GetComponent<UltimateCharacterLocomotion>(), reservation, InferController(clone), prefabAddress: address, notify: notify);
                    byEntity[entity.Id].PrefabDefaultActive = prefab.activeSelf;
                    committed = true;
                    operation.Complete(result);
                }, Cleanup);
            }
            catch { Cleanup(); throw; }
            void Cleanup()
            {
                if (reservation != null) reserved.Remove(reservation);
                try
                {
                    if (!committed)
                    {
                        if (entity != null) entities.RequestDestroy(entity);
                        else if (clone != null) EntityService.DestroyObject(clone);
                    }
                }
                finally { staging.Dispose(); }
            }
        }

        /// <summary>Copies the original construction recipe, not the character's live combat/inventory state.</summary>
        internal CharacterDefinition CopyDefinition(Record record)
        {
            if (record.Definition == null) throw new InvalidOperationException("This character was attached or spawned from a complete prefab and has no construction recipe.");
            return JsonUtility.FromJson<CharacterDefinition>(JsonUtility.ToJson(record.Definition));
        }

        internal LuaOperation Clone(Record record, SpawnOptions options, ResourceScope owner)
        {
            Horizen.Networking.NetworkAuthority.RequireOffline(record.Entity.Object);
            var definition = CopyDefinition(record);
            definition.id = options.Id;
            definition.name = options.Name ?? record.Entity.Object.name;
            definition.position = options.Position ?? record.Entity.Object.transform.position;
            definition.rotation = options.Rotation ?? record.Entity.Object.transform.rotation;
            definition.active = options.Active ?? record.Entity.Object.activeSelf;
            return Create(definition, null, owner);
        }

        internal DynValue Attach(EntityRecord entity, string id)
        {
            if (byEntity.TryGetValue(entity.Id, out var existing))
            {
                if (existing.PendingRecipe) throw new InvalidOperationException("Character recipe construction is pending.");
                if (id != null && id != existing.Id) throw new ArgumentException("Character already has a different id.");
                return entity.Handle;
            }
            var locomotion = entity.Object.GetComponent<UltimateCharacterLocomotion>();
            if (locomotion == null) throw new ArgumentException("Entity has no UCC locomotion component.");
            var reservation = Reserve(id);
            try { return Publish(entity, locomotion, reservation, InferController(entity.Object)); }
            finally { if (reservation != null) reserved.Remove(reservation); }
        }

        internal DynValue Find(string id) => records.TryGetValue(id, out var record) && record.Alive && !record.PendingRecipe ? record.Entity.Handle : DynValue.Nil;
        internal DynValue FindByName(string name)
        {
            foreach (var record in records.Values) if (record.Alive && !record.PendingRecipe && record.Entity.Object.name == name) return record.Entity.Handle;
            return DynValue.Nil;
        }
        internal DynValue All(string controller = null)
        {
            var list = new Table(script);
            var index = 0;
            foreach (var record in records.Values)
                if (record.Alive && !record.PendingRecipe && (controller == null || record.Controller == controller)) list.Set(++index, record.Entity.Handle);
            return DynValue.NewTable(list);
        }
        internal Record Resolve(DynValue handle, bool requireAlive = true)
        {
            var entity = entities.Resolve(handle, requireAlive);
            if (!byEntity.TryGetValue(entity.Id, out var record) || (requireAlive && !record.Alive))
                throw new ScriptRuntimeException("Expected a live Horizen character.");
            return record;
        }
        /// <summary>Resolves a registered native character for engine-owned behavior nodes.</summary>
        internal Record FindNative(GameObject target)
        {
            if (target == null) return null;
            var relay = target.GetComponent<EntityRelay>();
            return relay != null && relay.Owner == entities && byEntity.TryGetValue(relay.EntityId, out var record) && record.Alive && !record.PendingRecipe ? record : null;
        }

        private string Reserve(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (id.StartsWith("@", StringComparison.Ordinal) || records.ContainsKey(id) || !reserved.Add(id))
                throw new ArgumentException("Character id is reserved or already in use: " + id);
            return id;
        }
        private DynValue Publish(EntityRecord entity, UltimateCharacterLocomotion locomotion, string id, string controller, CharacterDefinition definition = null, string prefabAddress = null, bool notify = true, GameObject[] constructionModels = null)
        {
            ExecutionPolicy.RequireAllocation(entity.Scope);
            id ??= "@" + entity.Id;
            var record = new Record(entity, locomotion, id, controller) { Definition = definition == null ? null : JsonUtility.FromJson<CharacterDefinition>(JsonUtility.ToJson(definition)), PrefabAddress = prefabAddress, PendingRecipe = !notify, ConstructionModels = constructionModels ?? Array.Empty<GameObject>() };
            records.Add(id, record);
            byEntity.Add(entity.Id, record);
            ResourceScope.Registration registration = null;
            try
            {
                registration = entity.Scope.Track(new Registration(() =>
                {
                    records.Remove(id);
                    byEntity.Remove(entity.Id);
                }));
                CharacterBindings.Populate(this, record, script);
                record.Control = new CharacterControl(record, entities, script);
                entity.Scope.Track(record.Control);
                new CharacterControlBindings(script, record, entities, assets, scheduler).Register();
                if (entity.Owned && entity.Object.activeInHierarchy && controller == "player" && locomotion.LookSource is not Opsive.UltimateCharacterController.Camera.CameraController)
                {
                    var player = Horizen.Gameplay.Inputs.InputService.FindPlayerInput(entity.Object);
                    if (player != null)
                    {
                        if (player.TryGetComponent<Opsive.Shared.Input.InputSystem.UnityInputSystem>(out var nativeInput))
                            nativeInput.DisablePlayerInput = false;
                        player.DeactivateInput();
                        NativeEvents.ExecuteEvent<bool>(entity.Object, "OnEnableGameplayInput", false);
                        if (locomotion.LookSource == null)
                        {
                            if (!entity.Object.TryGetComponent<DetachedLookSource>(out var fallback))
                                fallback = entity.Object.AddComponent<DetachedLookSource>();
                            NativeEvents.ExecuteEvent<ILookSource>(entity.Object, "OnCharacterAttachLookSource", fallback);
                        }
                    }
                }
                record.Inventory = new CharacterInventory(script, record, entities, assets, scheduler, handle => Resolve(handle).Inventory);
                entity.Scope.Track(record.Inventory);
                record.Inventory.Register();
                record.Presentation = new CharacterPresentation(script, record, entities, assets, scheduler);
                entity.Scope.Track(record.Presentation);
                record.Presentation.Register();
                if (notify) entities.Events.Emit("global:character.created", entity.Handle);
                return entity.Handle;
            }
            catch { record.Presentation?.Dispose(); record.Inventory?.Dispose(); record.Control?.Dispose(); registration?.Dispose(); records.Remove(id); byEntity.Remove(entity.Id); throw; }
        }
        private static string InferController(GameObject root) => root.GetComponent<UltimateCharacterLocomotionHandler>() != null ? "player" : "ai";

        internal void Poll()
        {
            foreach (var record in records.Values) record.Control?.Poll();
        }

        internal void Destroy(Record record) => entities.DestroyLocal(record.Entity);
        private static bool Ready(LuaOperation operation)
        {
            if (!operation.IsDone) return false;
            if (operation.Error != null) throw new InvalidOperationException(operation.Error);
            return true;
        }
        internal sealed class Record
        {
            internal readonly EntityRecord Entity;
            internal readonly UltimateCharacterLocomotion Locomotion;
            internal readonly string Id;
            internal string Controller;
            internal CharacterDefinition Definition;
            internal GameObject[] ConstructionModels = Array.Empty<GameObject>();
            internal string PrefabAddress;
            internal bool PendingRecipe;
            internal bool PrefabDefaultActive = true;
            internal DynValue Recipe;
            internal CharacterControl Control;
            internal CharacterInventory Inventory;
            internal CharacterPresentation Presentation;
            internal bool Alive => Entity.Alive && Locomotion != null;
            internal Record(EntityRecord entity, UltimateCharacterLocomotion locomotion, string id, string controller)
            { Entity = entity; Locomotion = locomotion; Id = id; Controller = controller; }
        }
        internal sealed class SpawnOptions
        {
            internal string Id, Name;
            internal Vector3? Position;
            internal Quaternion? Rotation;
            internal bool? Active;
        }
        private sealed class Registration : IDisposable
        {
            private Action action;
            internal Registration(Action action) => this.action = action;
            public void Dispose() { var callback = action; action = null; callback?.Invoke(); }
        }
    }
}
