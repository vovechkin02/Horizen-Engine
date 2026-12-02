using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Networking;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character.Abilities.Items;
using Opsive.UltimateCharacterController.Inventory;
using Opsive.UltimateCharacterController.Items;
using Opsive.UltimateCharacterController.Objects.CharacterAssist;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using NativeInventory = Opsive.UltimateCharacterController.Inventory.Inventory;

namespace Horizen.Characters.Inventory
{
    internal sealed partial class CharacterInventory
    {
        private void RequireOfflineWorld()
        {
            if (NetworkAuthority.SessionActive) throw new ScriptRuntimeException("World pickup and equipment transfer are offline-only operations.");
        }

        /// <summary>Finds real native pickup colliders without publishing persistent handles to pooled objects.</summary>
        private ItemPickup[] NearbyPickups(float radius)
        {
            RequireOfflineWorld();
            var hits = new Collider[256];
            var count = Physics.OverlapSphereNonAlloc(record.Entity.Object.transform.position, radius, hits, ~0, QueryTriggerInteraction.Collide);
            if (count == hits.Length) throw new InvalidOperationException("Pickup query capacity exceeded; use a smaller radius.");
            var pickups = new HashSet<ItemPickup>();
            for (var i = 0; i < count; i++)
            {
                var pickup = hits[i].GetComponentInParent<ItemPickup>();
                if (pickup != null && pickup.isActiveAndEnabled && !pickup.IsDepleted && !NetworkAuthority.IsNetworked(pickup.gameObject)) pickups.Add(pickup);
            }
            var origin = record.Entity.Object.transform.position;
            return pickups.Where(p => (p.transform.position - origin).sqrMagnitude <= radius * radius)
                .OrderBy(p => (p.transform.position - origin).sqrMagnitude).ThenBy(p => p.GetEntityId()).ToArray();
        }

        private Dictionary<ItemType, int> PickupContents(ItemPickup pickup)
        {
            var result = new Dictionary<ItemType, int>();
            var entries = pickup.GetItemDefinitionAmounts();
            if (entries == null || entries.Length == 0 || entries.Length > 128) throw new InvalidOperationException("Pickup has no supported item definitions.");
            foreach (var entry in entries)
            {
                var definition = entry.ItemDefinition as ItemType;
                if (definition == null || Collection?.GetItemType(definition.ID) != definition || entry.Amount <= 0 || IsDynamic(definition))
                    throw new InvalidOperationException("Pickup requires canonical collection definitions, not character-local equipment.");
                var total = checked((result.TryGetValue(definition, out var amount) ? amount : 0) + entry.Amount);
                if (total > definition.Capacity) throw new InvalidOperationException("Pickup exceeds definition capacity.");
                result[definition] = total;
                foreach (var prefab in definition.Prefabs ?? Array.Empty<GameObject>())
                {
                    NetworkAuthority.RequireLocalHierarchy(prefab);
                    if (prefab == null || !prefab.TryGetComponent<CharacterItem>(out var item) || item.SlotID < 0 || item.SlotID >= native.SlotCount)
                        throw new InvalidOperationException("Pickup item prefab is incompatible with the receiving inventory.");
                }
            }
            return result;
        }

        private DynValue PickupSnapshot(ItemPickup pickup)
        {
            var data = new Table(script); var items = new Table(script); var index = 0;
            var contents = PickupContents(pickup);
            data.Set("position", Vector(script, pickup.transform.position));
            data.Set("distance", DynValue.NewNumber(Vector3.Distance(pickup.transform.position, record.Entity.Object.transform.position)));
            data.Set("canCollect", Bool(!pickup.AlwaysPickup && contents.All(pair => (long)native.GetItemIdentifierAmount(pair.Key) + pair.Value <= pair.Key.Capacity)));
            foreach (var pair in contents)
            {
                var entry = new Table(script); entry.Set("definition", Definition(pair.Key)); entry.Set("amount", Num(pair.Value));
                items.Set(++index, DynValue.NewTable(entry));
            }
            data.Set("items", DynValue.NewTable(items));
            return DynValue.NewTable(data);
        }

        private DynValue ListPickups(float radius)
        {
            var result = new Table(script); var index = 0;
            foreach (var pickup in NearbyPickups(radius))
            {
                try { result.Set(++index, PickupSnapshot(pickup)); }
                catch (InvalidOperationException) { index--; }
                catch (ScriptRuntimeException) { index--; }
            }
            return DynValue.NewTable(result);
        }

        private DynValue CollectPickup(ItemPickup pickup, float radius)
        {
            RequireOfflineWorld();
            if (pickup == null || !pickup.isActiveAndEnabled || pickup.IsDepleted || pickup.AlwaysPickup || NetworkAuthority.IsNetworked(pickup.gameObject)) throw new InvalidOperationException("Pickup is not available for an explicit collection request.");
            if ((pickup.transform.position - record.Entity.Object.transform.position).sqrMagnitude > radius * radius) throw new InvalidOperationException("Pickup is outside collection range.");
            var contents = PickupContents(pickup);
            var previous = contents.ToDictionary(pair => pair.Key, pair => native.GetItemIdentifierAmount(pair.Key));
            // Native ItemPickup may consume a pickup after partial collection; reject insufficient capacity first.
            if (contents.Any(pair => (long)previous[pair.Key] + pair.Value > pair.Key.Capacity)) return DynValue.Nil;
            pickup.DoItemPickup(record.Entity.Object, native, -1, true, true);
            var result = new Table(script); var index = 0;
            foreach (var pair in contents)
            {
                var amount = native.GetItemIdentifierAmount(pair.Key) - previous[pair.Key];
                if (amount <= 0) continue;
                var entry = new Table(script); entry.Set("definition", Definition(pair.Key)); entry.Set("amount", Num(amount));
                result.Set(++index, DynValue.NewTable(entry));
            }
            return index == 0 ? DynValue.Nil : DynValue.NewTable(result);
        }

        /// <summary>Uses the same validated pickup path for native tactical actions.</summary>
        internal bool CollectTacticalPickup(GameObject target, float radius)
        {
            Check(true);
            return !CollectPickup(target.GetComponent<ItemPickup>(), radius).IsNil();
        }

        private DynValue PickupNearest(float radius)
        {
            foreach (var pickup in NearbyPickups(radius))
            {
                // Only skip validation failures; never retry after entering a native pickup mutation.
                Dictionary<ItemType, int> contents;
                try { contents = PickupContents(pickup); }
                catch (InvalidOperationException) { continue; }
                catch (ScriptRuntimeException) { continue; }
                if (pickup.AlwaysPickup || contents.Any(pair => (long)native.GetItemIdentifierAmount(pair.Key) + pair.Value > pair.Key.Capacity)) continue;
                return CollectPickup(pickup, radius);
            }
            return DynValue.Nil;
        }

        /// <summary>Transfers a canonical unequipped single-slot item by recreating its authored prefab on the destination.</summary>
        private bool TransferEquipment(CharacterInventory target, ItemType definition)
        {
            RequireOfflineWorld(); target.Check(true); target.RequireOfflineWorld();
            if (target == this) throw new ArgumentException("Source and destination must differ.");
            if (Collection?.GetItemType(definition.ID) != definition || target.Collection?.GetItemType(definition.ID) != definition || definition.Capacity != 1 || definition.Prefabs == null || definition.Prefabs.Length != 1 || IsDynamic(definition) || target.IsDynamic(definition))
                throw new InvalidOperationException("Equipment transfer requires one canonical single-capacity, single-prefab item.");
            var prefab = definition.Prefabs[0]; NetworkAuthority.RequireLocalHierarchy(prefab);
            if (prefab == null || !prefab.TryGetComponent<CharacterItem>(out var template) || template.SlotID < 0 || template.SlotID >= native.SlotCount || template.SlotID >= target.native.SlotCount)
                throw new InvalidOperationException("Invalid or incompatible equipment slot.");
            var sourceItem = native.GetCharacterItem(definition, template.SlotID);
            if (sourceItem == null || native.GetItemIdentifierAmount(definition) != 1 || target.native.GetItemIdentifierAmount(definition) != 0 || target.native.HasCharacterItem(definition)) return false;
            if (native.GetActiveCharacterItem(template.SlotID) == sourceItem || record.Locomotion.ActiveItemAbilityCount != 0 || target.record.Locomotion.ActiveItemAbilityCount != 0)
                throw new InvalidOperationException("Unequip the equipment and stop item abilities on both characters first.");
            if (native is NativeInventory inventory && inventory.RemoveExceptions != null && inventory.RemoveExceptions.Contains(definition)) return false;
            if (target.native is NativeInventory destination && destination.RemoveExceptions != null && destination.RemoveExceptions.Contains(definition)) throw new InvalidOperationException("Destination protects this equipment from rollback.");
            if ((sourceItem.ItemActions?.Length ?? 0) != 0 || template.GetComponents<Opsive.UltimateCharacterController.Items.Actions.CharacterItemAction>().Length != 0)
                return TransferAuthoredMagazine(target, definition, sourceItem);
            var received = target.Add(definition, 1, template.SlotID, false, false);
            if (received != 1) return false;
            try
            {
                if (native.RemoveItemIdentifierAmount(definition, template.SlotID, 1, false, true, true).amountRemoved == 1) return true;
            }
            catch
            {
                if (native.GetItemIdentifierAmount(definition) == 1) target.native.RemoveItemIdentifierAmount(definition, template.SlotID, 1, false, true, true);
                throw;
            }
            target.native.RemoveItemIdentifierAmount(definition, template.SlotID, 1, false, true, true);
            return false;
        }

        private DynValue DefinitionInfo(ItemType item)
        {
            var table = new Table(script); var categories = new Table(script);
            table.Set("id", DynValue.NewNumber(item.ID)); table.Set("name", DynValue.NewString(item.name)); table.Set("capacity", Num(item.Capacity));
            table.Set("local", Bool(runtimeDefinitions.ContainsKey(item.ID))); table.Set("prefabCount", Num(item.Prefabs?.Length ?? 0));
            var index = 0;
            foreach (var category in Collection?.Categories ?? Array.Empty<Category>())
                if (category != null && item.CategoryIDs.Contains(category.ID)) categories.Set(++index, DynValue.NewString(category.name));
            table.Set("categories", DynValue.NewTable(categories)); return DynValue.NewTable(table);
        }
    }
}
