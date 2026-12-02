using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Networking.Characters;
using Horizen.Persistence;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Inventory;
using Opsive.UltimateCharacterController.Items;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters.Inventory
{
    /// <summary>Restricted loadout construction and idle checkpoints for server-local recipe simulations.</summary>
    internal sealed partial class CharacterInventory
    {
        internal DynValue BuildNetworkItem(DynValue value, ServerRecipePermit permit, Action validateCommit = null)
        {
            RequireRecipeMutation(permit);
            var recipe = Table(LuaDataCodec.Copy(script, value));
            var dependencies = Table(recipe.Get("definitions"));
            for (var i = 1; i <= dependencies.Length; i++) ValidateDefinitionRecipe(Table(dependencies.Get(i)), true, permit);
            return CreateItemRecipe(DynValue.NewTable(recipe), permit, validateCommit);
        }

        internal bool EquipNetworkItem(uint id, int group, bool active, ServerRecipePermit permit, bool immediate = false)
        {
            RequireRecipeMutation(permit);
            var item = Resolve(DynValue.NewNumber(id), false);
            return item != null && native.GetItemIdentifierAmount(item) > 0 && group >= 0 && group < manager.CategoryCount && Equip(item, group, active, immediate);
        }

        internal void RestoreNetworkStacks(Table stacks, ServerRecipePermit permit)
        {
            RequireRecipeMutation(permit);
            for (var i = 1; i <= stacks.Length; i++)
            {
                var row = Table(stacks.Get(i));
                var item = ValidateDefinitionRecipe(Table(row.Get("definition")), true, permit);
                if ((item.Prefabs?.Length ?? 0) != 0 || IsDynamic(item)) throw new InvalidOperationException("Only stack-only definitions may be restored as reserves.");
                var target = Count(row.Get("amount"));
                var current = native.GetItemIdentifierAmount(item);
                if (current > target || target > item.Capacity) throw new InvalidOperationException("Native stack exceeds the requested checkpoint amount or capacity.");
                if (current < target) Add(item, target - current, -1, false, false);
                if (native.GetItemIdentifierAmount(item) != target) throw new InvalidOperationException("Native inventory rejected the requested stack amount.");
            }
        }

        /// <summary>Restores an offline archive's exact reserve roster without consuming magazine rounds.</summary>
        internal void RestoreArchiveStacks(Table stacks)
        {
            RequireRecipeMutation();
            var expected = new Dictionary<uint, int>();
            for (var i = 1; i <= stacks.Length; i++)
            {
                var row = Table(stacks.Get(i));
                var item = ValidateDefinitionRecipe(Table(row.Get("definition")), true);
                var amount = Count(row.Get("amount"));
                if ((item.Prefabs?.Length ?? 0) != 0 || IsDynamic(item) || amount > item.Capacity || !expected.TryAdd(item.ID, amount))
                    throw new InvalidOperationException("Invalid archive reserve roster.");
                var current = native.GetItemIdentifierAmount(item);
                if (current < amount) Add(item, amount - current, -1, false, false);
                else if (current > amount) native.RemoveItemIdentifierAmount(item, current - amount);
                if (native.GetItemIdentifierAmount(item) != amount) throw new InvalidOperationException("Native reserve restoration failed.");
            }
            foreach (var identifier in native.GetAllItemIdentifiers().Where(value => value != null).ToArray())
            {
                if (native.GetItemIdentifierAmount(identifier) <= 0 || expected.ContainsKey(identifier.ID) || itemRecipes.Keys.Any(item => item != null && item.ItemIdentifier == identifier)) continue;
                if (!(identifier.GetItemDefinition() is ItemType definition) || (definition.Prefabs?.Length ?? 0) != 0 || IsDynamic(identifier))
                    throw new InvalidOperationException("Unexpected authored equipment in reconstructed inventory.");
                native.RemoveItemIdentifierAmount(identifier, native.GetItemIdentifierAmount(identifier));
                if (native.GetItemIdentifierAmount(identifier) != 0) throw new InvalidOperationException("Unexpected reserve could not be cleared.");
            }
        }

        /// <summary>Captures idle generated items and exact native active equipment sets for an offline archive.</summary>
        internal void CaptureArchiveLoadout(Table destination)
        {
            CaptureNetworkLoadout(destination, null, true);
            var savedRules = CaptureArchiveRules();
            if (savedRules.Table.Length != 0) destination.Set("itemRules", savedRules);
            destination.Set("equipment", ArchiveEquipment());
        }

        private DynValue ArchiveEquipment()
        {
            if (manager.CategoryCount > 32 || native.SlotCount > 64) throw new InvalidOperationException("Unsupported equipment group or slot count.");
            var groups = new Table(script); var slots = new Table(script);
            for (var group = 0; group < manager.CategoryCount; group++)
            {
                var entry = new Table(script);
                var active = manager.GetActiveItemSet(group);
                entry.Set("category", DynValue.NewNumber(manager.ItemSetGroups[group].CategoryID));
                entry.Set("active", Bool(active != null));
                if (active != null)
                {
                    var identifiers = new Table(script);
                    var items = active.ItemIdentifiers ?? Array.Empty<Opsive.Shared.Inventory.IItemIdentifier>();
                    if (items.Length > 64) throw new InvalidOperationException("Unsupported equipment set size.");
                    for (var slot = 0; slot < items.Length; slot++) identifiers.Set(slot + 1, DynValue.NewNumber(items[slot]?.ID ?? 0));
                    entry.Set("state", DynValue.NewString(active.State ?? "")); entry.Set("slots", DynValue.NewTable(identifiers));
                }
                groups.Set(group + 1, DynValue.NewTable(entry));
            }
            for (var slot = 0; slot < native.SlotCount; slot++) slots.Set(slot + 1, DynValue.NewNumber(native.GetActiveCharacterItem(slot)?.ItemIdentifier?.ID ?? 0));
            var result = new Table(script); result.Set("groups", DynValue.NewTable(groups)); result.Set("slots", DynValue.NewTable(slots));
            return DynValue.NewTable(result);
        }

        internal void RestoreArchiveEquipment(Table source)
        {
            RequireRecipeMutation();
            if (!source.Get("itemRules").IsNil()) RestoreArchiveRules(Table(source.Get("itemRules")));
            var expected = Table(source.Get("equipment")); var groups = Table(expected.Get("groups"));
            if (groups.Length != manager.CategoryCount || Table(expected.Get("slots")).Length != native.SlotCount) throw new InvalidOperationException("Equipment roster mismatch.");
            manager.UpdateItemSets();
            for (var i = 1; i <= groups.Length; i++)
            {
                var group = manager.ItemSetGroups[i - 1]; var row = Table(groups.Get(i));
                if (row.Get("category").Number != group.CategoryID) throw new InvalidOperationException("Equipment category mismatch.");
                if (!Boolean(row.Get("active")))
                {
                    var current = manager.GetActiveItemSet(i - 1);
                    if (current != null && (current.EquipUnequip == null || !current.EquipUnequip.StartEquipUnequip(-1, false, true))) throw new InvalidOperationException("Native unequip rejected archive state.");
                    continue;
                }
                var ids = Table(row.Get("slots"));
                var candidates = group.ItemSetList.Where(set => set != null && (set.State ?? "") == row.Get("state").String && set.ItemIdentifiers != null && set.ItemIdentifiers.Length == ids.Length &&
                    Enumerable.Range(0, ids.Length).All(slot => (set.ItemIdentifiers[slot]?.ID ?? 0) == ids.Get(slot + 1).Number)).ToArray();
                if (candidates.Length != 1) throw new InvalidOperationException("Archived native equipment set cannot be resolved uniquely.");
                var desired = candidates[0];
                if (!desired.Active && (desired.EquipUnequip == null || !desired.Enabled || !desired.IsValid || !desired.CanSwitchTo || !desired.EquipUnequip.StartEquipUnequip(desired.Index, false, true)))
                    throw new InvalidOperationException("Native equip rejected archive state.");
            }
            if (!LuaDataCodec.Encode(ArchiveEquipment()).SequenceEqual(LuaDataCodec.Encode(DynValue.NewTable(expected)))) throw new InvalidOperationException("Native equipment did not converge immediately.");
            // Equipping must not silently change loaded ammunition, item-local values or reserve quantities.
            var actual = new Table(script); CaptureNetworkLoadout(actual, null, true);
            var expectedItems = Table(source.Get("items")); var actualItems = Table(actual.Get("items"));
            if (expectedItems.Length != actualItems.Length || !LuaDataCodec.Encode(source.Get("stacks")).SequenceEqual(LuaDataCodec.Encode(actual.Get("stacks")))) throw new InvalidOperationException("Equipment restoration changed inventory quantities.");
            for (var i = 1; i <= expectedItems.Length; i++)
                if (!LuaDataCodec.Encode(expectedItems.Get(i).Table.Get("state")).SequenceEqual(LuaDataCodec.Encode(actualItems.Get(i).Table.Get("state")))) throw new InvalidOperationException("Equipment restoration changed native item state.");
        }

        internal void CaptureNetworkLoadout(Table destination, ServerRecipePermit permit, bool allowEquipped = false)
        {
            RequireRecipeMutation(permit);
            if (record.Locomotion.ActiveItemAbilityCount != 0) throw new InvalidOperationException("Stop item abilities before capturing a loadout.");
            foreach (var definition in itemRecipes.Keys.Where(item => InstanceId(item) != null).Select(item => item.ItemIdentifier).Distinct()) RequireInstanceRoster(definition);
            var items = new Table(script);
            var stacks = new Table(script);
            var itemIndex = 0;
            var stackIndex = 0;
            foreach (var identifier in native.GetAllItemIdentifiers().Where(value => value != null).OrderBy(value => value.ID))
            {
                var amount = native.GetItemIdentifierAmount(identifier);
                if (amount <= 0) continue;
                if (!(identifier.GetItemDefinition() is ItemType definition)) throw new InvalidOperationException("Unsupported native item identity.");
                var built = ValidItems(identifier).Where(value => itemRecipes.ContainsKey(value)).OrderBy(value => value.SlotID).ToArray();
                if (built.Length != 0)
                {
                    if (built.Any(value => InstanceId(value) != null)) RequireInstanceRoster(identifier);
                    else if (built.Length != 1 || ValidItems(identifier).Length != 1) throw new InvalidOperationException("Multiple physical slots require explicit instance IDs.");
                    foreach (var item in built)
                    {
                        if (++itemIndex > 16) throw new InvalidOperationException("Checkpoint supports at most sixteen generated items.");
                        items.Set(itemIndex, ExportItemRecipe(item, true, permit, allowEquipped));
                    }
                }
                else
                {
                    if ((definition.Prefabs?.Length ?? 0) != 0 || IsDynamic(identifier) || ++stackIndex > 32)
                        throw new InvalidOperationException("Checkpoint contains an unsupported authored item or too many stacks.");
                    var row = new Table(script);
                    row.Set("definition", DefinitionRecipe(definition));
                    row.Set("amount", Num(amount));
                    stacks.Set(stackIndex, DynValue.NewTable(row));
                }
            }
            destination.Set("items", DynValue.NewTable(items));
            destination.Set("stacks", DynValue.NewTable(stacks));
        }
    }
}
