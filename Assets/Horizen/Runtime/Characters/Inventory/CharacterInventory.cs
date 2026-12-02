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
    /// <summary>Native inventory adapter. Lua handles identify native definitions; no shadow quantities or equipment state.</summary>
    internal sealed partial class CharacterInventory : IDisposable
    {
        private readonly Script script;
        private readonly CharacterService.Record record;
        private readonly EntityService entities;
        private readonly AssetService assets;
        private readonly LuaScheduler scheduler;
        private readonly Func<DynValue, CharacterInventory> resolveInventory;
        private readonly InventoryBase native;
        private readonly ItemSetManager manager;
        private readonly Dictionary<string, ItemType> aliases = new Dictionary<string, ItemType>(StringComparer.Ordinal);
        private readonly Dictionary<Table, ItemType> definitions = new Dictionary<Table, ItemType>();
        private readonly Dictionary<ItemType, DynValue> handles = new Dictionary<ItemType, DynValue>();
        private readonly Dictionary<string, ItemSetRuleBase> rules = new Dictionary<string, ItemSetRuleBase>(StringComparer.Ordinal);
        private readonly Dictionary<uint, ItemType> runtimeDefinitions = new Dictionary<uint, ItemType>();
        private readonly List<UnityEngine.Object> ownedObjects = new List<UnityEngine.Object>();
        private readonly List<CharacterItem> dynamicItems = new List<CharacterItem>();
        private bool disposed;
        private bool overflowReported;

        internal CharacterInventory(Script script, CharacterService.Record record, EntityService entities, AssetService assets, LuaScheduler scheduler, Func<DynValue, CharacterInventory> resolveInventory)
        {
            this.script = script;
            this.record = record;
            this.entities = entities;
            this.assets = assets;
            this.scheduler = scheduler;
            this.resolveInventory = resolveInventory;
            native = record.Entity.Object.GetComponent<InventoryBase>();
            manager = record.Entity.Object.GetComponent<ItemSetManager>();
            if (native == null || manager == null) return;
            var root = record.Entity.Object;
            NativeEvents.RegisterEvent<IItemIdentifier, int, int>(root, "OnInventoryAdjustItemIdentifierAmount", OnAmount);
            NativeEvents.RegisterEvent<IItemIdentifier, int, bool, bool>(root, "OnInventoryPickupItemIdentifier", OnPickup);
            NativeEvents.RegisterEvent<CharacterItem, int>(root, "OnInventoryEquipItem", OnEquip);
            NativeEvents.RegisterEvent<CharacterItem, int>(root, "OnInventoryUnequipItem", OnUnequip);
            NativeEvents.RegisterEvent<CharacterItem, int>(root, "OnInventoryRemoveItem", OnRemove);
            NativeEvents.RegisterEvent<CharacterItem>(root, "OnInventoryAddItem", OnAdd);
        }

        /// <summary>Rejects stale, uninitialized or network-authoritative mutations.</summary>
        private void Check(bool mutation = false)
        {
            if (disposed || !record.Alive || native == null || manager == null) throw new ScriptRuntimeException("Character has no live UCC inventory.");
            if (!manager.Initialized) throw new ScriptRuntimeException("Inventory is not initialized.");
            if (mutation)
            {
                record.Control.Check(true);
                if (!native.isActiveAndEnabled || !manager.Initialized) throw new ScriptRuntimeException("Inventory is not initialized or enabled.");
            }
        }

        internal bool Available => !disposed && record.Alive && native != null && manager != null && manager.Initialized;
        private ItemCollection Collection => manager.ItemCollection;

        /// <summary>Resolves a collection name, numeric native ID, registered address or opaque definition handle.</summary>
        private ItemType Resolve(DynValue value, bool required = true)
        {
            Check();
            ItemType item = null;
            if (value.Type == DataType.Table)
            {
                if (!definitions.TryGetValue(value.Table, out item)) throw new ScriptRuntimeException("Expected this inventory's item definition handle.");
            }
            else if (value.Type == DataType.Number)
            {
                var number = value.Number;
                if (number < 0 || number > uint.MaxValue || number != Math.Truncate(number) || double.IsNaN(number)) throw new ScriptRuntimeException("Invalid item ID.");
                if (!runtimeDefinitions.TryGetValue((uint)number, out item)) item = Collection?.GetItemType((uint)number);
            }
            else
            {
                var key = String(value);
                if (!aliases.TryGetValue(key, out item)) item = Collection?.GetItemType(key);
            }
            if (item == null && required) throw new ScriptRuntimeException("Unknown item. Load its Addressable definition first.");
            return item;
        }

        private DynValue Definition(ItemType item)
        {
            if (item == null) return DynValue.Nil;
            if (handles.TryGetValue(item, out var handle)) return handle;
            var table = new Table(script);
            table.Set("id", DynValue.NewNumber(item.ID));
            table.Set("name", DynValue.NewString(item.name));
            table.Set("capacity", DynValue.NewNumber(item.Capacity));
            handle = DynValue.NewTable(table);
            handles.Add(item, handle);
            definitions.Add(table, item);
            return handle;
        }

        private DynValue Snapshot(IItemIdentifier identifier)
        {
            if (identifier == null) return DynValue.Nil;
            var table = new Table(script);
            var item = identifier.GetItemDefinition() as ItemType;
            table.Set("definition", Definition(item));
            table.Set("name", DynValue.NewString(identifier.GetItemDefinition()?.name ?? "Unknown"));
            table.Set("amount", DynValue.NewNumber(native.GetItemIdentifierAmount(identifier)));
            if (item != null) table.Set("id", DynValue.NewNumber(item.ID));
            return DynValue.NewTable(table);
        }

        private DynValue ItemSnapshot(CharacterItem item)
        {
            if (item == null) return DynValue.Nil;
            if (item.ItemIdentifier == null) return DynValue.Nil;
            var table = Snapshot(item.ItemIdentifier).Table;
            table.Set("slot", DynValue.NewNumber(item.SlotID));
            table.Set("animatorItemId", DynValue.NewNumber(item.AnimatorItemID));
            table.Set("equipped", DynValue.NewBoolean(native.GetActiveCharacterItem(item.SlotID) == item));
            var identity = InstanceId(item);
            if (identity != null) { table.Set("instanceId", DynValue.NewString(identity)); table.Set("instanceAmount", Num(1)); }
            return DynValue.NewTable(table);
        }

        /// <summary>Resolves an Addressable ItemType against the canonical collection object and retains its lease.</summary>
        private DynValue WithItem(DynValue value, Func<ItemType, DynValue> action)
        {
            Check(true);
            var existing = Resolve(value, false);
            var address = existing == null ? String(value) : null;
            var staging = record.Entity.Scope.CreateChild("inventory-item-request");
            LuaOperation load = null;
            try
            {
                if (address != null) load = assets.Load(address, "itemDefinition", staging);
                return scheduler.Token(scheduler.CreateOperation(staging, operation =>
                {
                    Check(true);
                    var item = existing;
                    if (load != null)
                    {
                        if (!Ready(load)) return;
                        var lease = assets.Resolve(load.Result);
                        item = lease.Value as ItemType;
                        if (item == null || Collection == null || Collection.GetItemType(item.ID) != item)
                            throw new InvalidOperationException("Addressable item must be the same ItemType asset used by the character's collection.");
                        if (aliases.TryGetValue(address, out var cached) && cached != item) throw new InvalidOperationException("Conflicting item address.");
                        if (!aliases.ContainsKey(address))
                        {
                            lease.TransferTo(record.Entity.Scope);
                            aliases.Add(address, item);
                        }
                    }
                    operation.Complete(action(item));
                }, staging.Dispose));
            }
            catch { staging.Dispose(); throw; }
        }

        private static bool Ready(LuaOperation operation)
        {
            if (!operation.IsDone) return false;
            if (operation.Error != null) throw new InvalidOperationException(operation.Error);
            return true;
        }

        internal static int Integer(DynValue value, int min, int max)
        {
            if (value.Type != DataType.Number || double.IsNaN(value.Number) || value.Number < min || value.Number > max || value.Number != Math.Truncate(value.Number))
                throw new ScriptRuntimeException($"Expected integer {min}–{max}.");
            return (int)value.Number;
        }

        private int Slot(DynValue value, bool any = false) => Integer(value, any ? -1 : 0, native.SlotCount - 1);
        private int Group(DynValue value) => Integer(value, 0, manager.CategoryCount - 1);
        private static int Amount(DynValue value) => Integer(value, 0, 1000000);
        private static int Count(DynValue value) => Integer(value, 1, 1000000);
        private static DynValue Num(int value) => DynValue.NewNumber(value);
        private static DynValue Bool(bool value) => DynValue.NewBoolean(value);

        private int Add(ItemType item, int amount, int slot, bool pickup, bool equip)
        {
            if (amount == 0) return 0;
            RequireStackMutation(item);
            // Validate prefab slots before UCC indexes its native slot arrays.
            foreach (var prefab in item.Prefabs ?? Array.Empty<GameObject>())
            {
                Horizen.Networking.NetworkAuthority.RequireLocalHierarchy(prefab);
                if (prefab == null || !prefab.TryGetComponent<CharacterItem>(out var component) || component.SlotID < 0 || component.SlotID >= native.SlotCount)
                    throw new InvalidOperationException("Item definition has an invalid character item prefab or slot.");
            }
            var current = native.GetItemIdentifierAmount(item);
            var available = Math.Max(0L, (long)item.Capacity - current);
            amount = (int)Math.Min(amount, available);
            if (amount == 0) return 0;
            // Runtime-built items are not pooled prefabs. Revalidate them through the native inventory
            // when their quantity is restored after removal.
            foreach (var built in dynamicItems)
                if (built != null && ReferenceEquals(built.ItemIdentifier, item) && (slot == -1 || slot == built.SlotID))
                    native.OnCharacterItemSpawned(built);
            var spawn = item.Prefabs != null && item.Prefabs.Length > 0;
            return pickup ? native.PickupItem(item, slot, amount, true, equip, true, spawn) : native.AddItemIdentifierAmount(item, amount, spawn, slot);
        }

        private DynValue SetSnapshot(ItemSet set)
        {
            if (set == null) return DynValue.Nil;
            var table = new Table(script);
            table.Set("index", Num(set.Index));
            table.Set("group", Num(set.GroupIndex));
            table.Set("name", DynValue.NewString(set.State ?? ""));
            table.Set("active", Bool(set.Active));
            table.Set("valid", Bool(set.IsValid));
            table.Set("enabled", Bool(set.Enabled));
            table.Set("canSwitchTo", Bool(set.CanSwitchTo));
            var slots = new Table(script);
            var items = set.ItemIdentifiers ?? Array.Empty<IItemIdentifier>();
            for (var i = 0; i < items.Length; i++)
                if (items[i] != null) slots.Set(i, Snapshot(items[i]));
            table.Set("slots", DynValue.NewTable(slots));
            return DynValue.NewTable(table);
        }

        private bool Equip(ItemType item, int group, bool equip, bool immediate)
        {
            manager.UpdateItemSets();
            var set = manager.GetItemSet(item, group, true);
            if (set == null || set.EquipUnequip == null || !set.Enabled || !set.IsValid || (equip && !set.CanSwitchTo)) return false;
            if (set.Active == equip) return true;
            return set.EquipUnequip.StartEquipUnequip(equip ? set.Index : -1, false, immediate);
        }

        /// <summary>Registers the inventory API on the character's identity-checked Lua table.</summary>
        internal void Register()
        {
            var table = new Table(script);
            record.Entity.Handle.Table.Set("inventory", DynValue.NewTable(table));
            RegisterCombat();
            RegisterRecipeMethods(table);
            void Method(string name, int min, int max, Func<CallbackArguments, DynValue> action, bool mutation = false)
            {
                Bind(table, name, min + 1, max + 1, args =>
                {
                    if (args[0].Type != DataType.Table || args[0].Table != table) throw new ScriptRuntimeException("Expected inventory receiver.");
                    if (mutation) Horizen.Networking.NetworkAuthority.RequireScriptMutation(record.Entity);
                    Check(mutation);
                    return action(args);
                });
            }
            Bind(table, "isAvailable", 1, 1, args => Bool(args[0].Type == DataType.Table && args[0].Table == table && Available));
            Method("loadDefinition", 1, 1, a => WithItem(a[1], Definition), true);
            Method("getDefinition", 1, 1, a => Definition(Resolve(a[1])));
            Method("getDefinitionInfo", 1, 1, a => DefinitionInfo(Resolve(a[1])));
            Method("getCategories", 0, 0, a =>
            {
                var result = new Table(script); var index = 0;
                foreach (var category in Collection?.Categories ?? Array.Empty<Category>())
                    if (category != null) { var entry = new Table(script); entry.Set("id", DynValue.NewNumber(category.ID)); entry.Set("name", DynValue.NewString(category.name)); result.Set(++index, DynValue.NewTable(entry)); }
                return DynValue.NewTable(result);
            });
            Method("getDefinitions", 0, 0, a =>
            {
                var list = new Table(script); var i = 0;
                foreach (var item in Collection?.ItemTypes ?? Array.Empty<ItemType>()) if (item != null) list.Set(++i, Definition(item));
                foreach (var item in runtimeDefinitions.Values) list.Set(++i, Definition(item));
                return DynValue.NewTable(list);
            });
            Method("getAmount", 1, 1, a => Num(native.GetItemIdentifierAmount(Resolve(a[1]))));
            Method("contains", 1, 2, a => Bool(native.GetItemIdentifierAmount(Resolve(a[1])) >= (a.Count == 3 ? Count(a[2]) : 1)));
            Method("getItems", 0, 0, a =>
            {
                var list = new Table(script); var i = 0;
                foreach (var item in native.GetAllItemIdentifiers()) if (native.GetItemIdentifierAmount(item) > 0) list.Set(++i, Snapshot(item));
                return DynValue.NewTable(list);
            });
            Method("add", 2, 3, a => { var amount = Count(a[2]); var slot = a.Count == 4 ? Slot(a[3], true) : -1; return WithItem(a[1], item => Num(Add(item, amount, slot, false, false))); }, true);
            Method("pickup", 2, 4, a => { var amount = Count(a[2]); var slot = a.Count > 3 ? Slot(a[3], true) : -1; var equip = a.Count == 5 && Boolean(a[4]); return WithItem(a[1], item => Num(Add(item, amount, slot, true, equip))); }, true);
            Method("remove", 2, 2, a => Num(Remove(Resolve(a[1]), Count(a[2]))), true);
            Method("setAmount", 2, 2, a =>
            {
                var amount = Amount(a[2]);
                return WithItem(a[1], item =>
                {
                    var previous = native.GetItemIdentifierAmount(item);
                    if (previous < amount) Add(item, amount - previous, -1, false, false);
                    else if (previous > amount) Remove(item, previous - amount);
                    return Num(native.GetItemIdentifierAmount(item));
                });
            }, true);
            Method("getNearbyPickups", 0, 1, a => ListPickups(a.Count == 2 ? Bounded(a[1], 0.1f, 10) : 3));
            Method("pickupNearest", 0, 1, a => PickupNearest(a.Count == 2 ? Bounded(a[1], 0.1f, 10) : 3), true);
            Method("pickupWorld", 1, 2, a => CollectPickup(entities.Resolve(a[1]).Object.GetComponent<Opsive.UltimateCharacterController.Objects.CharacterAssist.ItemPickup>(), a.Count == 3 ? Bounded(a[2], 0.1f, 10) : 3), true);
            Method("transferEquipmentTo", 2, 2, a => Bool(TransferEquipment(resolveInventory(a[1]), Resolve(a[2]))), true);
            Method("transferTo", 3, 3, a => Num(Transfer(resolveInventory(a[1]), Resolve(a[2]), Count(a[3]))), true);
            Method("clear", 0, 0, a => Clear(false), true);
            Method("dropAll", 0, 0, a => Clear(true), true);
            Method("drop", 2, 3, a =>
            {
                var item = Resolve(a[1]); var amount = Count(a[2]); var slot = a.Count == 4 ? Slot(a[3], true) : -1;
                var result = Drop(item, slot, amount);
                var response = new Table(script); response.Set("removed", Num(result.amountRemoved)); response.Set("spawned", Bool(result.dropInstance != null));
                return DynValue.NewTable(response);
            }, true);
            Method("getSlotCount", 0, 0, a => Num(native.SlotCount));
            Method("getEquippedItem", 1, 1, a => ItemSnapshot(native.GetActiveCharacterItem(Slot(a[1]))));
            Method("getCharacterItem", 2, 2, a => ItemSnapshot(native.GetCharacterItem(Resolve(a[1]), Slot(a[2]))));
            Method("getCharacterItems", 0, 0, a =>
            {
                var list = new Table(script); var index = 0; var items = native.GetValidCharacterItems();
                for (var i = 0; i < items.Count; i++) if (items[i] != null && items[i].ItemIdentifier != null) list.Set(++index, ItemSnapshot(items[i]));
                return DynValue.NewTable(list);
            });
            Method("getSlots", 0, 0, a =>
            {
                var list = new Table(script);
                for (var i = 0; i < native.SlotCount; i++)
                {
                    var entry = new Table(script); entry.Set("id", Num(i)); entry.Set("equipped", ItemSnapshot(native.GetActiveCharacterItem(i)));
                    list.Set(i + 1, DynValue.NewTable(entry));
                }
                return DynValue.NewTable(list);
            });
            Method("equip", 1, 3, a => Bool(Equip(Resolve(a[1]), a.Count > 2 ? Group(a[2]) : 0, true, a.Count == 4 && Boolean(a[3]))), true);
            Method("unequip", 1, 3, a => Bool(Equip(Resolve(a[1]), a.Count > 2 ? Group(a[2]) : 0, false, a.Count == 4 && Boolean(a[3]))), true);
            Method("unequipAll", 0, 1, a =>
            {
                for (var i = 0; i < manager.CategoryCount; i++) manager.GetActiveItemSet(i)?.EquipUnequip?.StartEquipUnequip(-1, false, a.Count == 2 && Boolean(a[1]));
                return DynValue.Nil;
            }, true);
            Method("getSets", 0, 1, a =>
            {
                var group = a.Count == 2 ? Group(a[1]) : 0;
                var list = new Table(script); var i = 0;
                foreach (var set in manager.ItemSetGroups[group].ItemSetList) list.Set(++i, SetSnapshot(set));
                return DynValue.NewTable(list);
            });
            Method("getActiveSet", 0, 1, a => SetSnapshot(manager.GetActiveItemSet(a.Count == 2 ? Group(a[1]) : 0)));
            Method("equipSet", 1, 3, a =>
            {
                var group = a.Count > 2 ? Group(a[2]) : 0;
                manager.UpdateItemSets();
                var set = a[1].Type == DataType.String ? manager.GetItemSet(String(a[1]), group) : manager.GetItemSet(Integer(a[1], 0, manager.ItemSetGroups[group].ItemSetList.Count - 1), group);
                return Bool(set != null && set.EquipUnequip != null && set.Enabled && set.IsValid && set.CanSwitchTo && (set.Active || set.EquipUnequip.StartEquipUnequip(set.Index, false, a.Count == 4 && Boolean(a[3]))));
            }, true);
            foreach (var next in new[] { true, false })
            {
                Method(next ? "equipNext" : "equipPrevious", 0, 2, a =>
                {
                    var group = a.Count > 1 ? Group(a[1]) : 0;
                    manager.UpdateItemSets();
                    var index = manager.NextActiveItemSetIndex(group, manager.GetActiveItemSetIndex(group), next);
                    var set = index < 0 ? null : manager.GetItemSet(index, group);
                    return Bool(set != null && set.EquipUnequip != null && set.Enabled && set.IsValid && set.CanSwitchTo && (set.Active || set.EquipUnequip.StartEquipUnequip(index, false, a.Count == 3 && Boolean(a[2]))));
                }, true);
            }
            Method("getGroups", 0, 0, a =>
            {
                var list = new Table(script);
                for (var i = 0; i < manager.CategoryCount; i++)
                {
                    var group = manager.ItemSetGroups[i]; var entry = new Table(script);
                    entry.Set("index", Num(i)); entry.Set("name", DynValue.NewString(group.CategoryName)); entry.Set("categoryId", DynValue.NewNumber(group.CategoryID));
                    list.Set(i + 1, DynValue.NewTable(entry));
                }
                return DynValue.NewTable(list);
            });
            Method("createSet", 1, 1, a => CreateSet(Table(a[1])), true);
            Method("setDropPrefab", 1, 1, a => SetDropPrefab(String(a[1])), true);
            Method("addSetRule", 1, 2, a => AddRule(String(a[1]), a.Count == 3 ? Group(a[2]) : 0), true);
            Method("removeSet", 1, 2, a => RemoveRule(String(a[1]), a.Count == 3 ? Group(a[2]) : 0), true);
            Method("removeSetRule", 1, 2, a =>
            {
                return RemoveRule(String(a[1]), a.Count == 3 ? Group(a[2]) : 0);
            }, true);
            Method("setDefaultLoadout", 1, 1, a =>
            {
                if (!(native is NativeInventory inventory)) throw new InvalidOperationException("Default loadout requires UCC Inventory.");
                var entries = Table(a[1]); if (entries.Length > 256) throw new ArgumentException("Too many loadout entries.");
                var loadout = new ItemIdentifierAmount[entries.Length]; var used = new HashSet<ItemType>();
                for (var i = 0; i < entries.Length; i++)
                {
                    var entry = Table(entries.Get(i + 1)); var item = Resolve(entry.Get("item")); var count = Count(entry.Get("amount"));
                    if (HasIdentifiedItems(item) || !used.Add(item) || count > item.Capacity) throw new ArgumentException("Duplicate or over-capacity loadout entry.");
                    loadout[i] = new ItemIdentifierAmount((IItemIdentifier)item, count);
                }
                inventory.DefaultLoadout = loadout; return DynValue.Nil;
            }, true);
            Method("getDefaultLoadout", 0, 0, a =>
            {
                if (!(native is NativeInventory inventory)) throw new InvalidOperationException("Default loadout requires UCC Inventory.");
                var list = new Table(script); var i = 0;
                foreach (var entry in inventory.DefaultLoadout ?? Array.Empty<ItemIdentifierAmount>())
                {
                    var value = new Table(script); value.Set("item", Definition(entry.ItemDefinition as ItemType)); value.Set("amount", Num(entry.Amount)); list.Set(++i, DynValue.NewTable(value));
                }
                return DynValue.NewTable(list);
            });
            Method("loadDefaultLoadout", 0, 0, a =>
            {
                if (!(native is NativeInventory inventory)) throw new InvalidOperationException("Default loadout requires UCC Inventory.");
                foreach (var entry in inventory.DefaultLoadout ?? Array.Empty<ItemIdentifierAmount>())
                    if (entry.ItemDefinition is ItemType item && entry.Amount > 0) Add(item, entry.Amount, -1, false, false);
                NativeEvents.ExecuteEvent(record.Entity.Object, "OnInventoryLoadDefaultLoadoutComplete");
                return DynValue.Nil;
            }, true);
            Method("createDefinition", 1, 1, a => CreateDefinition(Table(a[1])), true);
            Method("createItem", 1, 1, a => CreateItem(Table(a[1])), true);
        }

        /// <summary>Transfers plain collection stacks between characters without copying or replacing item identity.</summary>
        private int Transfer(CharacterInventory target, ItemType item, int amount)
        {
            if (target == this) throw new ArgumentException("Source and destination must differ.");
            Horizen.Networking.NetworkAuthority.RequireScriptMutation(target.record.Entity);
            target.Check(true);
            if (Collection?.GetItemType(item.ID) != item || target.Collection?.GetItemType(item.ID) != item ||
                (item.Prefabs != null && item.Prefabs.Length > 0) || native.HasCharacterItem(item) || target.native.HasCharacterItem(item))
                throw new InvalidOperationException("Transfer currently requires a shared, non-physical collection item.");
            if (native is NativeInventory inventory && inventory.RemoveExceptions != null && inventory.RemoveExceptions.Contains(item)) return 0;
            var available = Math.Min((long)native.GetItemIdentifierAmount(item), (long)item.Capacity - target.native.GetItemIdentifierAmount(item));
            amount = (int)Math.Max(0L, Math.Min(available, amount));
            if (amount == 0) return 0;
            var removed = native.RemoveItemIdentifierAmount(item, amount);
            if (removed == 0) return 0;
            var received = target.native.AddItemIdentifierAmount(item, removed, false);
            if (received < removed) native.AddItemIdentifierAmount(item, removed - received, false);
            return received;
        }

        /// <summary>Clears every identifier, including ammunition and other non-physical stacks.</summary>
        private DynValue Clear(bool drop)
        {
            var removed = 0L;
            if (!drop && itemRecipes.Keys.Any(item => InstanceId(item) != null)) throw new InvalidOperationException("Remove identified equipment explicitly before clearing the inventory.");
            foreach (var identifier in native.GetAllItemIdentifiers().ToArray())
            {
                var count = native.GetItemIdentifierAmount(identifier);
                if (count <= 0) continue;
                if (drop && (IsDynamic(identifier) || identifier is ItemType runtime && runtimeDefinitions.ContainsKey(runtime.ID))) continue;
                removed += drop ? Drop(identifier, -1, count).amountRemoved : Remove(identifier, count);
            }
            return DynValue.NewNumber(removed);
        }

        /// <summary>Requests a native drop, avoiding overdraw and protected item duplication.</summary>
        private (int amountRemoved, GameObject dropInstance) Drop(IItemIdentifier identifier, int slot, int amount)
        {
            amount = Math.Min(amount, native.GetItemIdentifierAmount(identifier));
            if (amount <= 0) return (0, null);
            if (identifier is ItemType runtime && runtimeDefinitions.ContainsKey(runtime.ID))
                throw new InvalidOperationException("Character-local definitions cannot be dropped into the world before shared lifetime support is implemented.");
            if (IsDynamic(identifier)) throw new InvalidOperationException("Generated equipment has no shared recreation recipe; use an authored shared item prefab for world drops.");
            if (native is NativeInventory inventory && inventory.RemoveExceptions != null && inventory.RemoveExceptions.Contains(identifier.GetItemDefinition())) return (0, null);
            var characterItem = slot == -1 ? null : native.GetCharacterItem(identifier, slot);
            if (characterItem != null ? characterItem.DropPrefab == null : native.DropPrefab == null) return (0, null);
            return native.RemoveItemIdentifierAmount(identifier, slot, amount, true, true, !IsDynamic(identifier));
        }

        /// <summary>Loads a native pickup prefab for identifier drops and retains its asset lease.</summary>
        private DynValue SetDropPrefab(string address)
        {
            RequireOwned();
            var staging = record.Entity.Scope.CreateChild("drop-prefab");
            try
            {
                var load = assets.Load(address, "prefab", staging);
                return scheduler.Token(scheduler.CreateOperation(staging, operation =>
                {
                    Check(true);
                    if (!Ready(load)) return;
                    var lease = assets.Resolve(load.Result);
                    var prefab = (GameObject)lease.Value;
                    ValidatePickupPrefab(prefab);
                    assets.RetainWorldAsset(lease);
                    native.DropPrefab = prefab;
                    operation.Complete(DynValue.True);
                }, staging.Dispose));
            }
            catch { staging.Dispose(); throw; }
        }

        private bool IsDynamic(IItemIdentifier identifier) => dynamicItems.Any(item => item != null && item.ItemIdentifier == identifier);

        private int Remove(IItemIdentifier identifier, int amount)
        {
            RequireStackMutation(identifier);
            return IsDynamic(identifier) ? native.RemoveItemIdentifierAmount(identifier, -1, amount, false, true, false).amountRemoved : native.RemoveItemIdentifierAmount(identifier, amount);
        }

        private void RequireOwned()
        {
            if (!record.Entity.Owned) throw new InvalidOperationException("Runtime-owned definitions, rules and presentation require an engine-owned character.");
        }

        /// <summary>Creates a character-local native item type without altering any imported ItemCollection asset.</summary>
        internal DynValue CreateDefinition(Table options, Horizen.Networking.Characters.ServerRecipePermit permit = null)
        {
            Check(true);
            RequireRecipeMutation(permit);
            var name = String(options.Get("name"));
            var idValue = options.Get("id");
            if (idValue.Type != DataType.Number || idValue.Number <= 0 || idValue.Number > uint.MaxValue || idValue.Number != Math.Truncate(idValue.Number) || double.IsNaN(idValue.Number))
                throw new ArgumentException("A unique nonzero uint item ID is required.");
            var id = (uint)idValue.Number;
            if (runtimeDefinitions.Count >= 256 || Resolve(idValue, false) != null || Resolve(DynValue.NewString(name), false) != null) throw new ArgumentException("Duplicate definition or runtime definition capacity exceeded.");
            Keys(options, "id", "name", "capacity", "category", "categories");
            var categories = new List<Category>();
            if (!options.Get("categories").IsNil())
            {
                if (!options.Get("category").IsNil()) throw new ArgumentException("Use category or categories, not both.");
                var list = Table(options.Get("categories"));
                if (list.MetaTable != null || list.Length < 1 || list.Length > 32 || list.Pairs.Count() != list.Length) throw new ArgumentException("Expected one to 32 category names.");
                for (var i = 1; i <= list.Length; i++)
                {
                    var value = Collection?.GetCategory(String(list.Get(i)));
                    if (value == null || categories.Contains(value)) throw new ArgumentException("Unknown or duplicate category.");
                    categories.Add(value);
                }
            }
            else
            {
                var category = options.Get("category").IsNil() ? Collection?.Categories?.FirstOrDefault() : Collection?.GetCategory(String(options.Get("category")));
                if (category == null) throw new ArgumentException("Unknown item category.");
                categories.Add(category);
            }
            var capacity = options.Get("capacity").IsNil() ? 1 : Count(options.Get("capacity"));
            var item = ScriptableObject.CreateInstance<ItemType>();
            item.name = name;
            item.ID = id;
            item.Capacity = capacity;
            item.CategoryIDs = categories.Select(category => category.ID).ToArray();
            item.Prefabs = Array.Empty<GameObject>();
            item.Initialize(Collection);
            ownedObjects.Add(item);
            runtimeDefinitions.Add(id, item);
            aliases.Add(name, item);
            return Definition(item);
        }

        private void Emit(string name, Func<DynValue> payload)
        {
            if (!Available || record.Entity.PendingPublication || instanceEventSuppression != 0) return;
            try { entities.Events.Emit(record.Entity.Id + ":" + name, payload()); }
            catch (Exception ex) { if (!overflowReported) { overflowReported = true; Debug.LogWarning("Horizen inventory event dropped: " + ex.Message); } }
        }
        private void OnAmount(IItemIdentifier item, int previous, int current) => Emit("inventoryAmountChanged", () =>
        {
            var value = Snapshot(item); value.Table.Set("previousAmount", Num(previous)); value.Table.Set("amount", Num(current)); return value;
        });
        private void OnPickup(IItemIdentifier item, int amount, bool immediate, bool force) => Emit("itemPickedUp", () =>
        {
            var value = Snapshot(item); value.Table.Set("pickedUp", Num(amount)); return value;
        });
        private void OnEquip(CharacterItem item, int slot) => Emit("itemEquipped", () => ItemSnapshot(item));
        private void OnUnequip(CharacterItem item, int slot) => Emit("itemUnequipped", () => ItemSnapshot(item));
        private void OnRemove(CharacterItem item, int slot) => Emit("itemRemoved", () => ItemSnapshot(item));
        private void OnAdd(CharacterItem item) => Emit("itemAdded", () => ItemSnapshot(item));

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (native != null && manager != null && record.Entity.Object != null)
            {
                var root = record.Entity.Object;
                NativeEvents.UnregisterEvent<IItemIdentifier, int, int>(root, "OnInventoryAdjustItemIdentifierAmount", OnAmount);
                NativeEvents.UnregisterEvent<IItemIdentifier, int, bool, bool>(root, "OnInventoryPickupItemIdentifier", OnPickup);
                NativeEvents.UnregisterEvent<CharacterItem, int>(root, "OnInventoryEquipItem", OnEquip);
                NativeEvents.UnregisterEvent<CharacterItem, int>(root, "OnInventoryUnequipItem", OnUnequip);
                NativeEvents.UnregisterEvent<CharacterItem, int>(root, "OnInventoryRemoveItem", OnRemove);
                NativeEvents.UnregisterEvent<CharacterItem>(root, "OnInventoryAddItem", OnAdd);
            }
            // Runtime-built items are not pooled prefab instances. Remove our exact items from
            // native inventory before releasing their private definitions; never clear a global vendor pool.
            foreach (var item in dynamicItems.ToArray())
            {
                if (item == null) continue;
                try
                {
                    if (native != null && native.HasCharacterItem(item)) native.RemoveCharacterItem(item, false, false);
                }
                catch (Exception error) { Debug.LogWarning("Horizen generated item unregister: " + error.Message); }
                if (item != null)
                {
                    if (item.gameObject.activeSelf) item.gameObject.SetActive(false);
                    EntityService.DestroyObject(item.gameObject);
                }
            }
            foreach (var value in ownedObjects) EntityService.DestroyObject(value);
            ownedObjects.Clear(); runtimeDefinitions.Clear(); dynamicItems.Clear(); itemRecipes.Clear(); instanceVisuals.Clear();
            definitions.Clear(); handles.Clear(); aliases.Clear(); rules.Clear();
        }
    }
}
