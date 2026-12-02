using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Lifetimes;
using Horizen.Networking.Characters;
using Horizen.Characters.Control;
using Opsive.UltimateCharacterController.Items.Actions.Modules;
using Horizen.Scripting.Scheduling;
using Horizen.Persistence;
using MoonSharp.Interpreter;
using Opsive.Shared.Inventory;
using Opsive.UltimateCharacterController.Inventory;
using Opsive.UltimateCharacterController.Items;
using Opsive.UltimateCharacterController.Items.Actions;
using Opsive.UltimateCharacterController.Items.Actions.Modules.Shootable;
using Opsive.UltimateCharacterController.Traits;
using NativeAttribute = Opsive.UltimateCharacterController.Traits.Attribute;
using NativeInventory = Opsive.UltimateCharacterController.Inventory.Inventory;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters.Inventory
{
    internal sealed partial class CharacterInventory
    {
        /// <summary>Requires stable native item state, with an explicit read-only exception for archive capture.</summary>
        private void RequireIdleItem(CharacterItem item, ServerRecipePermit permit = null, bool allowEquipped = false)
        {
            RequireRecipeMutation(permit);
            if (item == null || item.ItemIdentifier == null || !ValidItems(item.ItemIdentifier).Contains(item) || native.GetItemIdentifierAmount(item.ItemIdentifier) <= 0 ||
                !allowEquipped && (native.GetActiveCharacterItem(item.SlotID) == item || item.IsActive()) || record.Locomotion.ActiveItemAbilityCount != 0)
                throw new InvalidOperationException("An owned item, idle item abilities and unequipped state for ordinary mutations are required.");
        }

        private static SimpleClip SupportedClip(ShootableAction action)
        {
            if (!(action.MainClipModule is SimpleClip clip) || clip.GetType() != typeof(SimpleClip) ||
                !(action.MainAmmoModule is ItemAmmo ammo) || ammo.GetType() != typeof(ItemAmmo) ||
                !(ammo.AmmoItemDefinition is ItemType) || ammo.AmmoItemIdentifier == null ||
                action.MainReloaderModule != null && action.IsReloading())
                throw new InvalidOperationException("State requires native SimpleClip and ItemAmmo, with no active reload.");
            return clip;
        }

        private string ActionLayout(CharacterItemAction action)
        {
            var groups = new List<Opsive.UltimateCharacterController.Items.Actions.Modules.ActionModuleGroupBase>();
            action.GetAllModuleGroups(groups);
            return string.Join("|", groups.Where(group => group != null).Select(group => group.GetModuleType().FullName + ":" +
                string.Join(",", group.BaseModules.Select(module => module == null ? "null" : module.GetType().FullName + ":" + module.Enabled))));
        }

        /// <summary>Captures native counts and idle item-local attributes; reserve inventory is deliberately separate.</summary>
        private DynValue CaptureState(CharacterItem item, ServerRecipePermit permit = null, bool allowEquipped = false)
        {
            RequireIdleItem(item, permit, allowEquipped);
            var state = new Table(script); var actions = new Table(script); var attributes = new Table(script);
            state.Set("schema", Num(1));
            state.Set("definitionId", DynValue.NewNumber(((ItemType)item.ItemIdentifier.GetItemDefinition()).ID));
            state.Set("slot", Num(item.SlotID));
            state.Set("amount", Num(StateAmount(item)));
            var identity = InstanceId(item);
            if (identity != null) state.Set("instanceId", DynValue.NewString(identity));
            var index = 0;
            foreach (var action in (item.ItemActions ?? Array.Empty<CharacterItemAction>()).OrderBy(action => action == null ? -1 : action.ID))
            {
                var equipped = native.GetActiveCharacterItem(item.SlotID) == item;
                if (action == null || (!allowEquipped && action.IsEquipped) || (allowEquipped && action.IsEquipped != equipped)) throw new InvalidOperationException("Unstable item action.");
                // Throwable and battery actions can own spawned objects, scheduling or toggle state.
                if (!(action is ShootableAction) && !(action is MeleeAction) && !(action is MagicAction) && !(action is ShieldAction))
                    throw new InvalidOperationException("No complete idle-state adapter for " + action.GetType().Name);
                var row = new Table(script);
                row.Set("id", Num(action.ID)); row.Set("type", DynValue.NewString(action.GetType().FullName));
                row.Set("layout", DynValue.NewString(ActionLayout(action)));
                if (action is ShootableAction shootable)
                {
                    var clip = SupportedClip(shootable);
                    var ammo = (ItemType)shootable.MainAmmoModule.AmmoItemDefinition;
                    row.Set("ammoId", DynValue.NewNumber(ammo.ID));
                    row.Set("clipSize", Num(clip.ClipSize)); row.Set("clipRemaining", Num(clip.ClipRemainingCount));
                }
                actions.Set(++index, DynValue.NewTable(row));
            }
            index = 0;
            foreach (var attribute in ItemAttributes(item).OrderBy(value => value.Name, StringComparer.Ordinal))
            {
                var row = new Table(script);
                row.Set("name", DynValue.NewString(attribute.Name)); row.Set("min", DynValue.NewNumber(attribute.MinValue));
                row.Set("max", DynValue.NewNumber(attribute.MaxValue)); row.Set("value", DynValue.NewNumber(attribute.Value));
                attributes.Set(++index, DynValue.NewTable(row));
            }
            state.Set("actions", DynValue.NewTable(actions)); state.Set("attributes", DynValue.NewTable(attributes));
            return LuaDataCodec.Copy(script, DynValue.NewTable(state));
        }

        private static NativeAttribute[] ItemAttributes(CharacterItem item)
        {
            var attributes = item.GetComponent<AttributeManager>()?.Attributes ?? Array.Empty<NativeAttribute>();
            if (attributes.Length > 32 || attributes.Any(value => value == null) || attributes.Select(value => value.Name).Distinct(StringComparer.Ordinal).Count() != attributes.Length)
                throw new InvalidOperationException("Unsupported item attribute layout.");
            // Attributes with automatic updates can have an in-flight native scheduler event.
            if (attributes.Any(value => value.AutoUpdateValueType.ToString() != "None"))
                throw new InvalidOperationException("Automatic item attributes require a dedicated state adapter.");
            return attributes;
        }

        private void ValidateStateEnvelope(DynValue value, Table options)
        {
            var state = Table(value);
            Keys(state, "schema", "definitionId", "slot", "amount", "actions", "attributes", "instanceId");
            Integer(state.Get("schema"), 1, 1);
            if (ItemInstanceIdentity.Read(state.Get("instanceId")) != ItemInstanceIdentity.Read(options.Get("instanceId"))) throw new ArgumentException("Item instance identity mismatch.");
            if (state.Get("definitionId").Type != DataType.Number || state.Get("definitionId").Number != Resolve(options.Get("definition")).ID ||
                Integer(state.Get("slot"), 0, native.SlotCount - 1) != Slot(options.Get("slot")) ||
                Count(state.Get("amount")) != (options.Get("amount").IsNil() ? 1 : Count(options.Get("amount"))))
                throw new ArgumentException("State identity differs from item recipe.");
            var actions = Table(state.Get("actions")); var attributes = Table(state.Get("attributes"));
            if (actions.Length > 8 || actions.Pairs.Count() != actions.Length || attributes.Length > 32 || attributes.Pairs.Count() != attributes.Length)
                throw new ArgumentException("Invalid state roster.");
        }

        /// <summary>Validates the complete state shape before changing native clip counts or attribute values.</summary>
        private void RestoreState(CharacterItem item, DynValue value, ServerRecipePermit permit = null)
        {
            var desired = Table(LuaDataCodec.Copy(script, value));
            var original = CaptureState(item, permit).Table;
            Keys(desired, "schema", "definitionId", "slot", "amount", "actions", "attributes", "instanceId");
            if (ItemInstanceIdentity.Read(desired.Get("instanceId")) != ItemInstanceIdentity.Read(original.Get("instanceId"))) throw new ArgumentException("Item instance identity mismatch.");
            foreach (var name in new[] { "schema", "definitionId", "slot", "amount" })
                if (desired.Get(name).Type != DataType.Number || desired.Get(name).Number != original.Get(name).Number)
                    throw new ArgumentException("Item state identity mismatch: " + name);
            var changes = new List<(Action Apply, Action Undo)>();
            var actions = Table(desired.Get("actions")); var previous = original.Get("actions").Table;
            if (actions.Length != previous.Length || actions.Pairs.Count() != actions.Length) throw new ArgumentException("Action roster mismatch.");
            for (var i = 1; i <= actions.Length; i++)
            {
                var row = Table(actions.Get(i)); var before = previous.Get(i).Table;
                Keys(row, "id", "type", "layout", "ammoId", "clipSize", "clipRemaining");
                foreach (var name in new[] { "id", "type", "layout", "ammoId", "clipSize" })
                    if (!LuaDataCodec.Encode(row.Get(name)).SequenceEqual(LuaDataCodec.Encode(before.Get(name)))) throw new ArgumentException("Action state layout mismatch: " + name);
                if (before.Get("clipSize").IsNil())
                {
                    if (!row.Get("clipRemaining").IsNil()) throw new ArgumentException("Action has no clip.");
                    continue;
                }
                var clip = SupportedClip((ShootableAction)item.GetItemAction((int)before.Get("id").Number));
                var count = Integer(row.Get("clipRemaining"), 0, clip.ClipSize);
                var old = clip.ClipRemainingCount;
                changes.Add((() => SetClipCount(clip, count), () => SetClipCount(clip, old)));
            }
            var attributes = Table(desired.Get("attributes")); previous = original.Get("attributes").Table;
            if (attributes.Length != previous.Length || attributes.Pairs.Count() != attributes.Length) throw new ArgumentException("Attribute roster mismatch.");
            var nativeAttributes = ItemAttributes(item);
            for (var i = 1; i <= attributes.Length; i++)
            {
                var row = Table(attributes.Get(i)); var before = previous.Get(i).Table;
                Keys(row, "name", "min", "max", "value");
                foreach (var name in new[] { "name", "min", "max" })
                    if (!LuaDataCodec.Encode(row.Get(name)).SequenceEqual(LuaDataCodec.Encode(before.Get(name)))) throw new ArgumentException("Attribute layout mismatch.");
                var attribute = nativeAttributes.Single(candidate => candidate.Name == String(row.Get("name")));
                var next = Bounded(row.Get("value"), attribute.MinValue, attribute.MaxValue); var old = attribute.Value;
                // Depletion can drop or destroy native equipment. Do not trigger that event during restore.
                if (next <= attribute.MinValue || old <= attribute.MinValue) throw new InvalidOperationException("Depleted attributes cannot be restored transactionally.");
                changes.Add((() => attribute.Value = next, () => attribute.Value = old));
            }
            var applied = 0;
            try
            {
                foreach (var change in changes) { applied++; change.Apply(); }
            }
            catch (Exception error)
            {
                var failures = new List<Exception> { error };
                for (var i = applied - 1; i >= 0; i--)
                    try { changes[i].Undo(); } catch (Exception rollback) { failures.Add(rollback); }
                if (failures.Count > 1) throw new AggregateException("Item state rollback incomplete.", failures);
                throw;
            }
        }

        private static void SetClipCount(SimpleClip clip, int count)
        {
            // UCC SetClipRemaining changes the actual clip list without removing reserve ammo.
            clip.SetClipRemaining(count);
            if (clip.ClipRemainingCount != count) throw new InvalidOperationException("Native clip rejected state.");
        }

        /// <summary>Limits authored state transfer to native simple magazine weapons with matching readable scalar configuration.</summary>
        private DynValue AuthoredMagazineConfiguration(CharacterItem item)
        {
            RequireIdleItem(item);
            if (item.ItemActions == null || item.ItemActions.Length != 1 || !(item.ItemActions[0] is ShootableAction action) || action.GetType() != typeof(ShootableAction) || ItemAttributes(item).Length != 0)
                throw new InvalidOperationException("Authored transfer supports only one native shootable action without item attributes.");
            SupportedClip(action);
            var allowed = new HashSet<string>(StringComparer.Ordinal)
            {
                "Simple", "Repeat", "HitscanShooter", "ProjectileShooter", "ItemAmmo", "SimpleClip", "BasicProjectile", "SpawnProjectile",
                "GenericShootableImpactModule", "GenericReloader", "DryFireSubstate", "SlotItemMonitorModule",
                "MuzzleEffect", "ShellEffect", "RecoilEffect", "CrosshairsSpread", "GenericItemEffects"
            };
            var row = new Table(script); var modules = new Table(script); var index = 0;
            row.Set("useRate", DynValue.NewNumber(action.UseRate));
            row.Set("layout", DynValue.NewString(ActionLayout(action)));
            foreach (var group in action.AllModuleGroups)
            foreach (var module in group.BaseModules)
            {
                if (module == null || !allowed.Contains(module.GetType().Name) || module.GetType().Assembly != typeof(ShootableAction).Assembly)
                    throw new InvalidOperationException("Unsupported authored weapon module.");
                // Visual effect modules with live pooled or scheduled state are not supported when enabled.
                if (module.Enabled && new[] { "MuzzleEffect", "ShellEffect", "RecoilEffect", "CrosshairsSpread", "GenericItemEffects" }.Contains(module.GetType().Name))
                    throw new InvalidOperationException("Disable authored stateful presentation modules before transfer.");
                var properties = new Table(script);
                foreach (var entry in CharacterProperties.List(script, module.GetType()).Table.Pairs)
                {
                    var name = String(entry.Value.Table.Get("name"));
                    properties.Set(name, CharacterProperties.Get(script, module, name));
                }
                modules.Set(++index, DynValue.NewTable(properties));
            }
            row.Set("modules", DynValue.NewTable(modules));
            var damage = new Table(script); index = 0;
            foreach (var effect in DamageEffects(action))
            {
                var entry = new Table(script);
                entry.Set("damage", DynValue.NewNumber(effect.DamageAmount)); entry.Set("context", Bool(effect.UseContextData));
                damage.Set(++index, DynValue.NewTable(entry));
            }
            row.Set("damage", DynValue.NewTable(damage));
            return DynValue.NewTable(row);
        }

        private bool TransferAuthoredMagazine(CharacterInventory target, ItemType definition, CharacterItem sourceItem)
        {
            RequireIdleItem(sourceItem); target.RequireRecipeMutation();
            var config = LuaDataCodec.Encode(AuthoredMagazineConfiguration(sourceItem));
            var state = CaptureState(sourceItem);
            var sourceAction = (ShootableAction)sourceItem.ItemActions[0];
            var ammo = (ItemType)sourceAction.MainAmmoModule.AmmoItemDefinition;
            if (Collection?.GetItemType(ammo.ID) != ammo || target.Collection?.GetItemType(ammo.ID) != ammo || (ammo.Prefabs?.Length ?? 0) != 0 || IsDynamic(ammo) || target.IsDynamic(ammo))
                throw new InvalidOperationException("Authored weapon transfer requires shared canonical stack-only ammunition.");
            var reserves = new Dictionary<ItemType, int> { [ammo] = target.native.GetItemIdentifierAmount(ammo) };
            CharacterItem candidate = null;
            try
            {
                if (target.Add(definition, 1, sourceItem.SlotID, false, false) != 1) throw new InvalidOperationException("Destination rejected equipment.");
                candidate = target.native.GetCharacterItem(definition, sourceItem.SlotID) ?? throw new InvalidOperationException("Destination did not instantiate equipment.");
                target.RestoreReserveCounts(reserves);
                if (!config.SequenceEqual(LuaDataCodec.Encode(target.AuthoredMagazineConfiguration(candidate)))) throw new InvalidOperationException("Authored weapon configuration differs from the source.");
                target.RestoreState(candidate, state);
                RemoveTransferredSource(sourceItem, definition, state);
                return true;
            }
            catch (Exception failure)
            {
                try
                {
                    candidate ??= target.native.GetCharacterItem(definition, sourceItem.SlotID);
                    if (target.native.GetItemIdentifierAmount(definition) != 0)
                        target.native.RemoveItemIdentifierAmount(definition, sourceItem.SlotID, 1, false, false, false);
                    if (candidate != null) { target.native.RemoveCharacterItem(candidate, false, false); target.native.DestroyCharacterItem(candidate, true); }
                    target.RestoreReserveCounts(reserves);
                }
                catch (Exception rollback) { throw new AggregateException("Destination rollback incomplete.", failure, rollback); }
                throw;
            }
        }

        private void RemoveTransferredSource(CharacterItem item, ItemType definition, DynValue state)
        {
            try
            {
                foreach (var action in (item.ItemActions ?? Array.Empty<CharacterItemAction>()).OfType<ShootableAction>()) SetClipCount(SupportedClip(action), 0);
                if (native.RemoveItemIdentifierAmount(definition, item.SlotID, 1, false, false, false).amountRemoved != 1 ||
                    !native.RemoveCharacterItem(item, false, false)) throw new InvalidOperationException("Native source removal failed.");
            }
            catch (Exception failure)
            {
                try
                {
                    if (native.GetItemIdentifierAmount(definition) == 0 && Add(definition, 1, item.SlotID, false, false) != 1)
                        throw new InvalidOperationException("Source quantity rollback failed.");
                    native.OnCharacterItemSpawned(item);
                    RestoreState(item, state);
                }
                catch (Exception rollback) { throw new AggregateException("Equipment transfer rollback incomplete.", failure, rollback); }
                throw;
            }
        }

        private int OwnedSlots(ItemType definition)
        {
            var count = 0;
            var items = native.GetValidCharacterItems();
            for (var i = 0; i < items.Count; i++)
                if (items[i] != null && ReferenceEquals(items[i].ItemIdentifier, definition)) count++;
            return count;
        }

        /// <summary>Recreates generated equipment on the destination and commits source removal in the same construction poll.</summary>
        private DynValue TransferRecipe(CharacterInventory target, CharacterItem item)
        {
            if (InstanceId(item) != null) return TransferInstance(target, item);
            RequireIdleItem(item); target.RequireRecipeMutation();
            if (target == this) throw new ArgumentException("Distinct inventories required.");
            var definition = (ItemType)item.ItemIdentifier.GetItemDefinition();
            if (definition.Capacity != 1 || native.GetItemIdentifierAmount(definition) != 1 ||
                OwnedSlots(definition) != 1)
                throw new InvalidOperationException("Transfer requires single-capacity, single-slot equipment.");
            if (native is NativeInventory source && source.RemoveExceptions != null && source.RemoveExceptions.Contains(definition))
                throw new InvalidOperationException("Source item is protected from removal.");
            var recipe = ExportItemRecipe(item, true);
            var destinationRecipe = target.ReadItemRecipe(recipe);
            var destinationDefinition = target.Resolve(destinationRecipe.Get("options").Table.Get("definition"));
            if (target.native.GetItemIdentifierAmount(destinationDefinition) != 0 || target.native.HasCharacterItem(destinationDefinition))
                throw new InvalidOperationException("Destination already contains the equipment.");
            if (target.native is NativeInventory destination && destination.RemoveExceptions != null && destination.RemoveExceptions.Contains(destinationDefinition))
                throw new InvalidOperationException("Destination item is protected from rollback.");
            var before = LuaDataCodec.Encode(recipe);
            var state = recipe.Table.Get("state");
            var result = target.CreateItem(Table(destinationRecipe.Get("options")), candidate =>
            {
                RequireIdleItem(item); target.RequireIdleItem(candidate);
                if (!before.SequenceEqual(LuaDataCodec.Encode(ExportItemRecipe(item, true)))) throw new InvalidOperationException("Source changed while destination was loading.");
                target.RestoreState(candidate, state);
                RemoveTransferredSource(item, definition, state);
            });
            // Link the target operation to both character lifetimes. Disposing a source before commit cancels construction.
            var child = scheduler.Resolve(result);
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
    }
}
