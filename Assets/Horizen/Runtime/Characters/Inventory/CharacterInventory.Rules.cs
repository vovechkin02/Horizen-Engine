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
        /// <summary>Creates an exact-slot native rule; UCC generates valid equipment sets from owned items.</summary>
        private DynValue CreateSet(Table options)
        {
            RequireOwned();
            Keys(options, "name", "group", "items");
            var key = String(options.Get("name"));
            if (rules.ContainsKey(key) || rules.Count >= 128) throw new ArgumentException("Duplicate rule name or rule capacity exceeded.");
            var groupIndex = options.Get("group").IsNil() ? 0 : Group(options.Get("group"));
            var group = manager.ItemSetGroups[groupIndex];
            var slots = new ItemType[native.SlotCount];
            var entries = Table(options.Get("items"));
            if (entries.MetaTable != null || entries.Pairs.Count() != entries.Length || entries.Length == 0 || entries.Length > slots.Length) throw new ArgumentException("Invalid set slot count.");
            for (var i = 1; i <= entries.Length; i++)
            {
                var entry = Table(entries.Get(i)); Keys(entry, "slot", "item"); var slot = Slot(entry.Get("slot"));
                if (slots[slot] != null) throw new ArgumentException("Duplicate slot in set.");
                slots[slot] = Resolve(entry.Get("item"));
            }
            var rule = ScriptableObject.CreateInstance<ItemTypeItemSetRule>();
            rule.name = key;
            rule.State = key.Replace("{", "{{").Replace("}", "}}");
            rule.ItemTypeSlots = slots;
            ownedObjects.Add(rule);
            rules.Add(key, rule);
            group.AddItemSetRule(rule);
            return DynValue.NewString(key);
        }

        /// <summary>Captures installed generated rules in native group order, excluding removed cached rules.</summary>
        private DynValue CaptureArchiveRules()
        {
            var result = new Table(script);
            for (var i = 0; i < manager.CategoryCount; i++)
            {
                var group = manager.ItemSetGroups[i];
                foreach (var rule in group.ItemSetRules)
                {
                    var registered = rules.Where(pair => ReferenceEquals(pair.Value, rule)).ToArray();
                    if (registered.Length == 0) continue; // Authored baseline rule is restored by the character recipe.
                    if (registered.Length != 1 || !(rule is ItemTypeItemSetRule exact) || !ownedObjects.Contains(exact) || exact.ItemTypeSlots == null || exact.ItemTypeSlots.Length != native.SlotCount)
                        throw new InvalidOperationException("Only generated exact-slot runtime rules are portable.");
                    if (result.Length >= 128) throw new InvalidOperationException("Archive rule capacity exceeded.");
                    var row = new Table(script); var entries = new Table(script);
                    row.Set("name", DynValue.NewString(registered[0].Key)); row.Set("group", Num(i)); row.Set("category", DynValue.NewNumber(group.CategoryID));
                    for (var slot = 0; slot < exact.ItemTypeSlots.Length; slot++)
                    {
                        var definition = exact.ItemTypeSlots[slot];
                        if (definition == null) continue;
                        var entry = new Table(script); entry.Set("slot", Num(slot)); entry.Set("definition", DefinitionRecipe(definition));
                        entries.Set(entries.Length + 1, DynValue.NewTable(entry));
                    }
                    row.Set("items", DynValue.NewTable(entries)); result.Set(result.Length + 1, DynValue.NewTable(row));
                }
            }
            return DynValue.NewTable(result);
        }

        private void RestoreArchiveRules(Table rows)
        {
            RequireRecipeMutation();
            for (var i = 1; i <= rows.Length; i++)
            {
                var row = Table(rows.Get(i)); var group = Group(row.Get("group"));
                if (row.Get("category").Number != manager.ItemSetGroups[group].CategoryID) throw new InvalidOperationException("Archive rule category mismatch.");
                var options = new Table(script); options.Set("name", row.Get("name")); options.Set("group", Num(group));
                var entries = new Table(script); var items = Table(row.Get("items"));
                for (var j = 1; j <= items.Length; j++)
                {
                    var input = Table(items.Get(j)); var definition = ValidateDefinitionRecipe(Table(input.Get("definition")), true);
                    var entry = new Table(script); entry.Set("slot", input.Get("slot")); entry.Set("item", DynValue.NewNumber(definition.ID));
                    entries.Set(j, DynValue.NewTable(entry));
                }
                options.Set("items", DynValue.NewTable(entries)); CreateSet(options);
            }
            manager.UpdateItemSets();
            if (!Horizen.Persistence.LuaDataCodec.Encode(CaptureArchiveRules()).SequenceEqual(Horizen.Persistence.LuaDataCodec.Encode(DynValue.NewTable(rows)))) throw new InvalidOperationException("Native rule roster did not converge.");
        }

        private DynValue RemoveRule(string key, int groupIndex)
        {
            var group = manager.ItemSetGroups[groupIndex];
            if (!rules.TryGetValue(key, out var rule) || !group.ItemSetRules.Contains(rule)) return DynValue.False;
            var active = manager.GetActiveItemSet(groupIndex);
            var next = manager.GetNextItemSet(groupIndex);
            if ((active != null && ReferenceEquals(active.ItemSetRule, rule)) || (next != null && ReferenceEquals(next.ItemSetRule, rule)))
                throw new InvalidOperationException("Unequip the active or pending set before removing its rule.");
            group.RemoveItemSetRule(rule);
            return DynValue.True;
        }

        private DynValue AddRule(string address, int groupIndex)
        {
            RequireOwned();
            if (rules.Count >= 128 && !rules.ContainsKey(address)) throw new ArgumentException("Rule capacity exceeded.");
            var staging = record.Entity.Scope.CreateChild("item-set-rule");
            try
            {
                var load = assets.Load(address, "itemSetRule", staging);
                return scheduler.Token(scheduler.CreateOperation(staging, operation =>
                {
                    Check(true); if (!Ready(load)) return;
                    var lease = assets.Resolve(load.Result);
                    var rule = (ItemSetRuleBase)lease.Value;
                    if (rules.TryGetValue(address, out var cached) && cached != rule) throw new InvalidOperationException("Conflicting rule identity.");
                    var group = manager.ItemSetGroups[groupIndex];
                    if (group.ItemSetRules.Contains(rule)) { operation.Complete(DynValue.False); return; }
                    group.AddItemSetRule(rule);
                    if (!rules.ContainsKey(address)) { lease.TransferTo(record.Entity.Scope); rules.Add(address, rule); }
                    operation.Complete(DynValue.True);
                }, staging.Dispose));
            }
            catch { staging.Dispose(); throw; }
        }

    }
}
