using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Assets;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Opsive.Shared.Inventory;
using Opsive.UltimateCharacterController.Inventory;
using Opsive.UltimateCharacterController.Items;
using Opsive.UltimateCharacterController.Utility.Builders;
using UnityEngine;
using NativeEvents = Opsive.Shared.Events.EventHandler;
using NativeInventory = Opsive.UltimateCharacterController.Inventory.Inventory;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters.Inventory
{
    internal sealed partial class CharacterInventory
    {
        /// <summary>Builds a native CharacterItem from a collection definition and separately loaded presentation assets.</summary>
        internal DynValue CreateItem(Table options, Action<CharacterItem> beforeCommit = null, Horizen.Networking.Characters.ServerRecipePermit permit = null, Action validateConstruction = null)
        {
            Check(true);
            RequireOwned();
            if (permit != null) permit.Require(record);
            else if (Horizen.Networking.NetworkAuthority.SessionActive) throw new InvalidOperationException("Runtime item construction is offline only.");
            Keys(options, "definition", "name", "slot", "animatorItemId", "amount", "model", "animator", "firstPerson", "invisibleMaterial", "actions", "thirdPersonModel", "thirdPersonAnimator", "attachments", "dropPrefab", "instanceId");
            var item = Resolve(options.Get("definition"));
            ValidateInstanceConstruction(item, options);
            var name = options.Get("name").IsNil() ? item.name : String(options.Get("name"));
            var slot = Slot(options.Get("slot"));
            var animatorId = options.Get("animatorItemId").IsNil() ? 0 : Integer(options.Get("animatorItemId"), 0, int.MaxValue);
            var quantity = options.Get("amount").IsNil() ? 1 : Count(options.Get("amount"));
            var model = options.Get("model").IsNil() ? null : String(options.Get("model"));
            var animator = options.Get("animator").IsNil() ? null : String(options.Get("animator"));
            if (model == null && animator != null) throw new ArgumentException("Animator requires model.");
            var firstPerson = options.Get("firstPerson").IsNil() || Boolean(options.Get("firstPerson"));
            var invisible = options.Get("invisibleMaterial").IsNil() ? null : String(options.Get("invisibleMaterial"));
            if (!firstPerson && model != null && invisible == null) throw new ArgumentException("Third-person presentation requires an invisible shadow material address.");
            var thirdModel = options.Get("thirdPersonModel").IsNil() ? null : String(options.Get("thirdPersonModel"));
            var thirdAnimator = options.Get("thirdPersonAnimator").IsNil() ? null : String(options.Get("thirdPersonAnimator"));
            if (thirdModel != null && (!firstPerson || model == null || invisible == null)) throw new ArgumentException("Dual perspective requires a first-person model and an invisible shadow material.");
            if (thirdAnimator != null && thirdModel == null) throw new ArgumentException("Third-person animator requires thirdPersonModel.");
            var actions = ParseActions(options.Get("actions"), model);
            var attachments = ParseAttachments(options.Get("attachments"));
            var dropAddress = options.Get("dropPrefab").IsNil() ? null : String(options.Get("dropPrefab"));
            if (dropAddress != null && runtimeDefinitions.ContainsKey(item.ID)) throw new ArgumentException("Local definitions cannot use world drop prefabs.");
            if (actions.Any(action => action.Ammo == item)) throw new ArgumentException("Weapon and ammunition definitions must be distinct.");
            if (item.Prefabs != null && item.Prefabs.Length != 0) throw new ArgumentException("Use inventory:add for a definition with prebuilt character items.");
            var recipe = MakeItemRecipe(options);
            // Read from the detached recipe so asynchronous callers cannot change options after validation.
            var staging = record.Entity.Scope.CreateChild("dynamic-item");
            GameObject built = null;
            CharacterItem characterItem = null;
            var registered = false;
            var committed = false;
            var visualRoots = new List<GameObject>();
            Transform[] previousChildren = null;
            Transform[] parents = null;
            var addedAmount = 0;
            var transferredLeases = new List<AssetLease>();
            Dictionary<ItemType, int> reserveBefore = null;
            Dictionary<CharacterItem, DynValue> siblingStates = null;
            Dictionary<ItemType, int> observedAmounts = null;
            var suppressEvents = false;
            try
            {
                var modelLoad = model == null ? null : assets.Load(model, "prefab", staging);
                var animatorLoad = animator == null ? null : assets.Load(animator, "animatorController", staging);
                var invisibleLoad = invisible == null ? null : assets.Load(invisible, "material", staging);
                var thirdLoad = thirdModel == null ? null : assets.Load(thirdModel, "prefab", staging);
                var thirdAnimatorLoad = thirdAnimator == null ? null : assets.Load(thirdAnimator, "animatorController", staging);
                var dropLoad = dropAddress == null ? null : assets.Load(dropAddress, "prefab", staging);
                foreach (var action in actions)
                    if (action.ProjectileAddress != null) action.ProjectileLoad = assets.Load(action.ProjectileAddress, "prefab", staging);
                foreach (var attachment in attachments) attachment.Load = assets.Load(attachment.Address, "prefab", staging);
                return scheduler.Token(scheduler.CreateOperation(staging, operation =>
                {
                    Check(true);
                    if ((modelLoad != null && !Ready(modelLoad)) || (animatorLoad != null && !Ready(animatorLoad)) || (invisibleLoad != null && !Ready(invisibleLoad))) return;
                    if (permit != null) permit.Require(record);
                    else if (Horizen.Networking.NetworkAuthority.SessionActive) throw new InvalidOperationException("Network session started during item construction.");
                    if ((thirdLoad != null && !Ready(thirdLoad)) || (thirdAnimatorLoad != null && !Ready(thirdAnimatorLoad)) || (dropLoad != null && !Ready(dropLoad))) return;
                    foreach (var action in actions) if (action.ProjectileLoad != null && !Ready(action.ProjectileLoad)) return;
                    foreach (var attachment in attachments) if (!Ready(attachment.Load)) return;
                    foreach (var action in actions)
                    {
                        if (action.ProjectileLoad == null) continue;
                        var prefab = (GameObject)assets.Resolve(action.ProjectileLoad.Result).Value;
                        ValidateProjectile(prefab, action.Type);
                        if (action.ExpectedFuse.HasValue)
                        {
                            var grenade = prefab.GetComponent<Opsive.UltimateCharacterController.Objects.Grenade>();
                            if (grenade == null || Math.Abs(grenade.Lifespan - action.ExpectedFuse.Value) > 0.0001f) throw new InvalidOperationException("Authored native grenade fuse differs from the recipe contract.");
                        }
                    }
                    foreach (var attachment in attachments) ValidateVisual((GameObject)assets.Resolve(attachment.Load.Result).Value);
                    var dropPrefab = dropLoad == null ? null : (GameObject)assets.Resolve(dropLoad.Result).Value;
                    if (dropPrefab != null) ValidatePickupPrefab(dropPrefab);
                    validateConstruction?.Invoke();
                    ValidateInstanceConstruction(item, Table(recipe.Table.Get("options")));
                    if (native.GetCharacterItem(item, slot) != null) throw new InvalidOperationException("A native item already occupies this definition and slot.");
                    if (ItemInstanceIdentity.Read(recipe.Table.Get("options").Table.Get("instanceId")) != null)
                        siblingStates = RequireInstanceRoster(item).ToDictionary(sibling => sibling, sibling => CaptureState(sibling, permit));
                    if ((long)native.GetItemIdentifierAmount(item) + quantity > item.Capacity) throw new InvalidOperationException("Item capacity exceeded.");
                    if (beforeCommit != null)
                    {
                        if (record.Locomotion.ActiveItemAbilityCount != 0) throw new InvalidOperationException("Stateful construction requires idle item abilities.");
                        reserveBefore = new Dictionary<ItemType, int>();
                        foreach (var ammunition in actions.Select(action => action.Ammo).Where(value => value != null).Distinct())
                        {
                            if ((ammunition.Prefabs?.Length ?? 0) != 0 || IsDynamic(ammunition)) throw new InvalidOperationException("Stateful construction requires stack-only ammunition.");
                            reserveBefore.Add(ammunition, native.GetItemIdentifierAmount(ammunition));
                        }
                    }
                    var root = record.Entity.Object;
                    var visual = modelLoad == null ? null : (GameObject)assets.Resolve(modelLoad.Result).Value;
                    Horizen.Networking.NetworkAuthority.RequireLocalHierarchy(visual);
                    var controller = animatorLoad == null ? null : (RuntimeAnimatorController)assets.Resolve(animatorLoad.Result).Value;
                    var thirdVisual = thirdLoad == null ? (firstPerson ? null : visual) : (GameObject)assets.Resolve(thirdLoad.Result).Value;
                    var firstVisual = firstPerson ? visual : null;
                    var thirdController = thirdAnimatorLoad == null ? (firstPerson ? null : controller) : (RuntimeAnimatorController)assets.Resolve(thirdAnimatorLoad.Result).Value;
                    ValidateVisual(firstVisual); ValidateVisual(thirdVisual);
                    var firstPlacement = firstVisual == null ? null : FindPresentationSlot(root, slot, true);
                    var thirdPlacement = thirdVisual == null ? null : FindPresentationSlot(root, slot, false);
                    GameObject firstPersonBase = null;
#if FIRST_PERSON_CONTROLLER
                    if (firstPlacement != null)
                    {
                        var baseObject = firstPlacement.GetComponentInParent<Opsive.UltimateCharacterController.FirstPersonController.Character.Identifiers.FirstPersonBaseObject>(true);
                        if (baseObject == null) throw new InvalidOperationException("First-person slot requires a native first-person base object.");
                        firstPersonBase = baseObject.gameObject;
                    }
#endif
                    if (actions.Length > 0 && (record.Locomotion.FirstPersonPerspective ? firstVisual == null : thirdVisual == null))
                        throw new InvalidOperationException("The current character perspective requires a corresponding visual model for dynamic actions.");
                    if (root.GetComponentInChildren<ItemPlacement>() == null) throw new InvalidOperationException("Missing native ItemPlacement.");
                    // Snapshot only the two presentation mounts and item placement so failure can remove builder-created visual roots.
                    parents = new[] { firstPlacement?.transform, thirdPlacement?.transform, root.GetComponentInChildren<ItemPlacement>().transform }.Where(value => value != null).Distinct().ToArray();
                    previousChildren = parents.SelectMany(parent => parent.Cast<Transform>()).ToArray();
                    // Builder constructs the item beneath the character's ItemPlacement. Do not mutate the shared definition or prefab.
                    if (siblingStates != null)
                    {
                        observedAmounts = actions.Select(action => action.Ammo).Where(value => value != null).Append(item).Distinct().ToDictionary(value => value, value => native.GetItemIdentifierAmount(value));
                        instanceEventSuppression++; suppressEvents = true;
                    }
                    built = ItemBuilder.BuildItem(name, item, animatorId, root, slot, false,
                        firstVisual != null, firstPersonBase, null, firstVisual, firstPlacement, firstPerson ? controller : null,
                        thirdVisual != null, thirdVisual, thirdPlacement, thirdController, invisibleLoad == null ? null : (Material)assets.Resolve(invisibleLoad.Result).Value, null, activate: false);
                    if (built == null) throw new InvalidOperationException("Native item builder failed.");
                    visualRoots.AddRange(parents.SelectMany(parent => parent.Cast<Transform>()).Where(child => !previousChildren.Contains(child) && child.gameObject != built).Select(child => child.gameObject));
                    characterItem = built.GetComponent<CharacterItem>();
                    if (!root.GetComponentsInChildren<Animator>(true).Any(value => value.runtimeAnimatorController != null))
                    {
                        characterItem.EquipEvent.WaitForAnimationEvent = false;
                        characterItem.EquipCompleteEvent.WaitForAnimationEvent = false;
                        characterItem.UnequipEvent.WaitForAnimationEvent = false;
                        characterItem.UnequipCompleteEvent.WaitForAnimationEvent = false;
                    }
                    // Build native attachments against cloned visuals, not the source prefab.
                    InstallAttachments(built, attachments);
                    ConfigureActions(built, actions);
                    if (dropPrefab != null) characterItem.DropPrefab = dropPrefab;
                    // Native pools may retain spawned projectiles and pickups after character teardown.
                    foreach (var action in actions) if (action.ProjectileLoad != null) assets.RetainWorldAsset(assets.Resolve(action.ProjectileLoad.Result));
                    if (dropLoad != null) assets.RetainWorldAsset(assets.Resolve(dropLoad.Result));
                    characterItem.Initialize((IItemIdentifier)item);
                    built.SetActive(true);
                    ConfigureItemAttributes(built, actions);
                    registered = native.HasCharacterItem(characterItem);
                    if (!registered) { native.OnCharacterItemSpawned(characterItem); registered = true; }
                    addedAmount = native.AddItemIdentifierAmount(item, quantity, false, slot);
                    if (addedAmount != quantity) throw new InvalidOperationException("Native inventory rejected requested quantity.");
                    characterItem.Pickup();
                    void Keep(LuaOperation load)
                    {
                        if (load == null) return;
                        var lease = assets.Resolve(load.Result);
                        lease.TransferTo(record.Entity.Scope);
                        transferredLeases.Add(lease);
                    }
                    Keep(modelLoad); Keep(animatorLoad); Keep(invisibleLoad); Keep(thirdLoad); Keep(thirdAnimatorLoad);
                    foreach (var attachment in attachments) Keep(attachment.Load);
                    dynamicItems.Add(characterItem);
                    itemRecipes.Add(characterItem, recipe);
                    if (InstanceId(characterItem) != null)
                    {
                        if (!RequireInstanceRoster(item).Contains(characterItem)) throw new InvalidOperationException("Native physical construction did not converge.");
                        instanceVisuals.Add(characterItem, visualRoots.Distinct().ToArray());
                        foreach (var sibling in siblingStates)
                            if (!Horizen.Persistence.LuaDataCodec.Encode(sibling.Value).SequenceEqual(Horizen.Persistence.LuaDataCodec.Encode(CaptureState(sibling.Key, permit)))) RestoreState(sibling.Key, sibling.Value, permit);
                    }
                    var snapshot = ItemSnapshot(characterItem);
                    if (reserveBefore != null) RestoreReserveCounts(reserveBefore);
                    operation.RequireCommit();
                    beforeCommit?.Invoke(characterItem);
                    committed = true;
                    if (suppressEvents)
                    {
                        instanceEventSuppression--; suppressEvents = false;
                        Emit("itemAdded", () => snapshot);
                        foreach (var pair in observedAmounts) PublishInstanceAmount(pair.Key, pair.Value);
                    }
                    operation.Complete(snapshot);
                }, () =>
                {
                    try
                    {
                        if (!committed && built != null)
                        {
                            if (characterItem != null) { dynamicItems.Remove(characterItem); itemRecipes.Remove(characterItem); instanceVisuals.Remove(characterItem); }
                            if (addedAmount > 0 && native != null) native.RemoveItemIdentifierAmount(item, slot, addedAmount, false, false, false);
                            if (native != null && characterItem != null && (registered || native.HasCharacterItem(characterItem)))
                            {
                                native.RemoveCharacterItem(characterItem, false, false);
                                native.DestroyCharacterItem(characterItem, true);
                            }
                            else EntityService.DestroyObject(built);
                        }
                    }
                    finally
                    {
                        try
                        {
                            if (!committed)
                            {
                                if (parents != null && previousChildren != null && built == null)
                                    visualRoots.AddRange(parents.Where(parent => parent != null).SelectMany(parent => parent.Cast<Transform>()).Where(child => !previousChildren.Contains(child)).Select(child => child.gameObject));
                                foreach (var visualRoot in visualRoots.Distinct()) if (visualRoot != null) EntityService.DestroyObject(visualRoot);
                                foreach (var lease in transferredLeases) lease.Dispose();
                                if (reserveBefore != null && Available && native.isActiveAndEnabled) RestoreReserveCounts(reserveBefore);
                                if (observedAmounts != null && Available && native.isActiveAndEnabled)
                                    RestoreReserveCounts(observedAmounts.Where(pair => pair.Key != item).ToDictionary(pair => pair.Key, pair => pair.Value));
                                if (siblingStates != null && Available && native.isActiveAndEnabled)
                                    foreach (var sibling in siblingStates) RestoreState(sibling.Key, sibling.Value, permit);
                            }
                        }
                        finally { if (suppressEvents) { instanceEventSuppression--; suppressEvents = false; } staging.Dispose(); }
                    }
                }));
            }
            catch { staging.Dispose(); throw; }
        }

        /// <summary>Restores native reserve stacks independently of magazine state.</summary>
        private void RestoreReserveCounts(Dictionary<ItemType, int> counts)
        {
            foreach (var pair in counts)
            {
                var current = native.GetItemIdentifierAmount(pair.Key);
                if (current < pair.Value) Add(pair.Key, pair.Value - current, -1, false, false);
                else if (current > pair.Value) native.RemoveItemIdentifierAmount(pair.Key, -1, current - pair.Value, false, false, false);
                if (native.GetItemIdentifierAmount(pair.Key) != pair.Value) throw new InvalidOperationException("Native reserve restoration failed.");
            }
        }

    }
}
