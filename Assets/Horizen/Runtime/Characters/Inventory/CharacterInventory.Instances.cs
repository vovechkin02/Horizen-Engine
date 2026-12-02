using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Lifetimes;
using Horizen.Entities;
using UnityEngine;
using Horizen.Networking;
using Horizen.Persistence;
using MoonSharp.Interpreter;
using Opsive.Shared.Inventory;
using Opsive.UltimateCharacterController.Inventory;
using Opsive.UltimateCharacterController.Items;
using Opsive.UltimateCharacterController.Items.Actions;
using Opsive.UltimateCharacterController.Items.Actions.Modules.Shootable;
using static Horizen.Entities.LuaValues;
using NativeInventory = Opsive.UltimateCharacterController.Inventory.Inventory;

namespace Horizen.Characters.Inventory
{
    /// <summary>Stable identities for generated native CharacterItems; native inventory remains the quantity authority.</summary>
    internal sealed partial class CharacterInventory
    {
        private int instanceEventSuppression;
        private readonly Dictionary<CharacterItem, GameObject[]> instanceVisuals = new Dictionary<CharacterItem, GameObject[]>();

        private string InstanceId(CharacterItem item) => item != null && itemRecipes.TryGetValue(item, out var recipe) ? ItemInstanceIdentity.Read(recipe.Table.Get("options").Table.Get("instanceId")) : null;

        private CharacterItem[] ValidItems(IItemIdentifier identifier)
        {
            var result = new List<CharacterItem>();
            var items = native.GetValidCharacterItems();
            for (var i = 0; i < items.Count; i++)
                if (items[i] != null && (identifier == null || items[i].ItemIdentifier == identifier)) result.Add(items[i]);
            return result.ToArray();
        }

        private bool HasIdentifiedItems(IItemIdentifier definition) => itemRecipes.Keys.Any(item => item != null && item.ItemIdentifier == definition && InstanceId(item) != null);

        private void RequireStackMutation(IItemIdentifier definition)
        {
            if (HasIdentifiedItems(definition)) throw new InvalidOperationException("Use physical item instance operations for identified equipment.");
        }

        private CharacterItem[] RequireInstanceRoster(IItemIdentifier definition)
        {
            var items = ValidItems(definition);
            if (items.Length != native.GetItemIdentifierAmount(definition) || items.Any(item => InstanceId(item) == null) || items.Select(item => item.SlotID).Distinct().Count() != items.Length || items.Select(InstanceId).Distinct(StringComparer.Ordinal).Count() != items.Length)
                throw new InvalidOperationException("Native quantity and physical item roster differ. Mixed stacks or externally removed equipment cannot be archived or mutated by instance.");
            return items;
        }

        private void ValidateInstanceConstruction(ItemType definition, Table options)
        {
            ItemInstanceIdentity.ValidateOption(options);
            var key = ItemInstanceIdentity.Read(options.Get("instanceId"));
            if (key == null)
            {
                if (HasIdentifiedItems(definition)) throw new InvalidOperationException("Cannot mix a legacy recipe with identified items.");
                return;
            }
            if (!runtimeDefinitions.ContainsKey(definition.ID)) throw new InvalidOperationException("Identified physical equipment requires a character-local generated definition.");
            if (itemRecipes.Keys.Any(item => InstanceId(item) == key)) throw new InvalidOperationException("Item instance ID is already registered in this inventory.");
            RequireInstanceRoster(definition);
            if (!options.Get("actions").IsNil())
                foreach (var entry in Table(options.Get("actions")).Pairs)
                {
                    var action = String(Table(entry.Value).Get("type"));
                    if (action.Equals("Throwable", StringComparison.OrdinalIgnoreCase) || action.Equals("Usable", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Consumable and toggled items require a dedicated physical-state adapter.");
                }
            if (ValidItems(null).Any(item => (item.ItemActions ?? Array.Empty<CharacterItemAction>()).OfType<ShootableAction>().Any(action => ReferenceEquals((action.MainAmmoModule as ItemAmmo)?.AmmoItemIdentifier, definition))))
                throw new InvalidOperationException("A physical equipment definition cannot also be used as ammunition.");
            // Never allow the vendor's default or authored removal policy to turn a local identity into a definition-only pickup.
            if (native is NativeInventory inventory && (inventory.DefaultLoadout ?? Array.Empty<ItemIdentifierAmount>()).Any(entry => entry.ItemDefinition == definition && entry.Amount > 0))
                throw new InvalidOperationException("Identified equipment cannot share a default loadout definition.");
        }

        private CharacterItem Instance(DynValue value)
        {
            var key = ItemInstanceIdentity.Read(value) ?? throw new ArgumentException("Expected item instance ID.");
            var item = itemRecipes.Keys.SingleOrDefault(candidate => InstanceId(candidate) == key);
            if (item == null || !RequireInstanceRoster(item.ItemIdentifier).Contains(item)) throw new InvalidOperationException("Unknown or no longer owned physical item instance.");
            return item;
        }

        private DynValue Instances()
        {
            var result = new Table(script); var index = 0;
            foreach (var item in ValidItems(null).Where(item => InstanceId(item) != null).OrderBy(InstanceId, StringComparer.Ordinal))
            {
                RequireInstanceRoster(item.ItemIdentifier);
                result.Set(++index, ItemSnapshot(item));
            }
            return DynValue.NewTable(result);
        }

        private int StateAmount(CharacterItem item)
        {
            if (InstanceId(item) == null) return native.GetItemIdentifierAmount(item.ItemIdentifier);
            if (!RequireInstanceRoster(item.ItemIdentifier).Contains(item)) throw new InvalidOperationException("Item is not in the physical roster.");
            return 1;
        }

        private DynValue CreateInstance(Table options)
        {
            RequireRecipeMutation();
            // Normalize opaque handles first; do not encode raw handles or mutate the caller's table.
            var recipe = MakeItemRecipe(options).Table;
            var normalized = recipe.Get("options").Table;
            if (normalized.Get("instanceId").IsNil()) normalized.Set("instanceId", DynValue.NewString(Guid.NewGuid().ToString("N")));
            ItemInstanceIdentity.ValidateOption(normalized);
            return CreateItem(normalized);
        }

        /// <summary>Removes only the selected idle native item and never removes associated reserve identifiers.</summary>
        private void DetachInstance(CharacterItem item, DynValue state, Horizen.Networking.Characters.ServerRecipePermit permit = null)
        {
            RequireIdleItem(item, permit);
            var definition = (ItemType)item.ItemIdentifier.GetItemDefinition();
            var roster = RequireInstanceRoster(definition);
            var count = roster.Length;
            if (!roster.Contains(item) || native is NativeInventory inventory && inventory.RemoveExceptions != null && inventory.RemoveExceptions.Contains(definition)) throw new InvalidOperationException("Physical item is protected from removal.");
            var siblings = roster.Where(value => value != item).ToArray();
            var removed = ItemSnapshot(item);
            instanceEventSuppression++;
            try
            {
                foreach (var action in (item.ItemActions ?? Array.Empty<CharacterItemAction>()).OfType<ShootableAction>()) SetClipCount(SupportedClip(action), 0);
                if (native.RemoveItemIdentifierAmount(definition, item.SlotID, 1, false, false, false).amountRemoved != 1 || !native.RemoveCharacterItem(item, false, false))
                    throw new InvalidOperationException("Native physical removal rejected.");
                var remaining = RequireInstanceRoster(definition);
                if (!new HashSet<CharacterItem>(remaining).SetEquals(siblings)) throw new InvalidOperationException("Native removal changed sibling items.");
            }
            catch (Exception error)
            {
                try
                {
                    var current = native.GetItemIdentifierAmount(definition);
                    if (current < count && native.AddItemIdentifierAmount(definition, count - current, false, item.SlotID) != count - current) throw new InvalidOperationException("Quantity rollback failed.");
                    if (!ValidItems(definition).Contains(item)) native.OnCharacterItemSpawned(item);
                    if (!new HashSet<CharacterItem>(RequireInstanceRoster(definition)).SetEquals(roster)) throw new InvalidOperationException("Physical roster rollback failed.");
                    RestoreState(item, state, permit);
                }
                catch (Exception rollback) { throw new AggregateException("Physical removal rollback incomplete.", error, rollback); }
                throw;
            }
            finally { instanceEventSuppression--; }
            // The native removal is committed. Do not make a post-commit destroy failure duplicate the source.
            itemRecipes.Remove(item);
            removed.Table.Set("amount", Num(native.GetItemIdentifierAmount(definition)));
            Emit("itemRemoved", () => removed);
            PublishInstanceAmount(definition, count);
            try
            {
                if (native.DestroyCharacterItem(item, true))
                {
                    dynamicItems.Remove(item);
                    if (instanceVisuals.TryGetValue(item, out var visuals))
                        foreach (var visual in visuals) if (visual != null) { visual.SetActive(false); EntityService.DestroyObject(visual); }
                    instanceVisuals.Remove(item);
                }
                else UnityEngine.Debug.LogWarning("Horizen retained a removed physical item until character teardown.");
            }
            catch (Exception error) { UnityEngine.Debug.LogWarning("Horizen retained removed item: " + error.Message); }
        }

        private void PublishInstanceAmount(ItemType definition, int before)
        {
            var current = native.GetItemIdentifierAmount(definition);
            if (before == current) return;
            Emit("inventoryAmountChanged", () =>
            {
                var snapshot = Snapshot(definition);
                snapshot.Table.Set("previousAmount", Num(before)); snapshot.Table.Set("amount", Num(current));
                return snapshot;
            });
        }

        private DynValue TransferInstance(CharacterInventory target, CharacterItem item)
        {
            RequireRecipeMutation();
            NetworkAuthority.RequireScriptMutation(target.record.Entity);
            target.RequireRecipeMutation();
            if (target == this) throw new ArgumentException("Distinct inventories required.");
            var recipe = ExportItemRecipe(item, true);
            // All dependencies must already be available at the destination, as for the original transfer API.
            var detached = target.ReadItemRecipe(recipe);
            var targetDefinition = target.Resolve(detached.Get("options").Table.Get("definition"));
            if (target.native is NativeInventory targetInventory && targetInventory.RemoveExceptions != null && targetInventory.RemoveExceptions.Contains(targetDefinition)) throw new InvalidOperationException("Destination protects this definition from rollback.");
            var before = LuaDataCodec.Encode(recipe);
            var state = recipe.Table.Get("state");
            var child = scheduler.Resolve(target.CreateItem(Table(detached.Get("options")), candidate =>
            {
                RequireIdleItem(item); target.RequireIdleItem(candidate);
                if (!before.SequenceEqual(LuaDataCodec.Encode(ExportItemRecipe(item, true)))) throw new InvalidOperationException("Physical source changed while destination loaded.");
                target.RestoreState(candidate, state);
                DetachInstance(item, state);
            }));
            ResourceScope.Registration link = null;
            try
            {
                link = record.Entity.Scope.TrackDependency(child);
                var watcher = scheduler.CreateOperation(record.Entity.Scope, operation =>
                {
                    if (!child.IsDone) return;
                    if (child.Error != null) throw new InvalidOperationException(child.Error);
                    operation.Complete(child.Result);
                }, () => { link.Dispose(); if (!child.IsDone) child.Dispose(); });
                return scheduler.Token(watcher);
            }
            catch { link?.Dispose(); child.Dispose(); throw; }
        }

        private bool EquipInstance(CharacterItem item, int group, bool immediate)
        {
            RequireRecipeMutation();
            manager.UpdateItemSets();
            var candidates = manager.ItemSetGroups[group].ItemSetList.Where(set => set != null && set.Enabled && set.IsValid && set.CanSwitchTo && set.ItemIdentifiers != null && item.SlotID < set.ItemIdentifiers.Length && set.ItemIdentifiers[item.SlotID] == item.ItemIdentifier).ToArray();
            if (candidates.Length != 1) throw new InvalidOperationException("Physical item has zero or multiple matching native sets; select an explicit set instead.");
            var desired = candidates[0];
            return desired.Active || desired.EquipUnequip != null && desired.EquipUnequip.StartEquipUnequip(desired.Index, false, immediate);
        }
    }
}
