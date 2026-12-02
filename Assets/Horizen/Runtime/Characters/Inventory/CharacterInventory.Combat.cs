using System;
using System.Linq;
using Opsive.UltimateCharacterController.Items.Actions.Modules.Melee;
using Opsive.UltimateCharacterController.Items.Actions.Modules.Throwable;
using Opsive.UltimateCharacterController.Items.Actions.Modules.Magic;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character.Abilities.Items;
using Opsive.UltimateCharacterController.Items;
using Opsive.UltimateCharacterController.Items.Actions;
using Opsive.UltimateCharacterController.Items.Actions.Impact;
using Opsive.UltimateCharacterController.Items.Actions.Modules;
using Opsive.UltimateCharacterController.Items.Actions.Modules.Shootable;
using Opsive.UltimateCharacterController.Inventory;
using Opsive.UltimateCharacterController.Utility.Builders;
using Horizen.Characters.Control;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters.Inventory
{
    internal sealed partial class CharacterInventory
    {
        /// <summary>Registers combat operations against native equipped items and abilities.</summary>
        private void RegisterCombat()
        {
            var table = new Table(script);
            record.Entity.Handle.Table.Set("combat", DynValue.NewTable(table));
            void Method(string name, int min, int max, Func<CallbackArguments, DynValue> action, bool mutation = false)
            {
                Bind(table, name, min + 1, max + 1, args =>
                {
                    if (args[0].Type != DataType.Table || args[0].Table != table) throw new ScriptRuntimeException("Expected combat receiver.");
                    if (mutation) Horizen.Networking.NetworkAuthority.RequireScriptMutation(record.Entity);
                    Check(mutation);
                    return action(args);
                });
            }
            Method("getActions", 1, 1, a =>
            {
                var item = Equipped(Slot(a[1]));
                var result = new Table(script); var index = 0;
                foreach (var action in item.ItemActions ?? Array.Empty<CharacterItemAction>()) if (action != null) result.Set(++index, ActionSnapshot(action));
                return DynValue.NewTable(result);
            });
            Method("getAction", 2, 2, a => ActionSnapshot(ActionAt(a[1], a[2])));
            Method("getWeapon", 2, 2, a => WeaponSnapshot(ActionAt(a[1], a[2]) as ShootableAction ?? throw new ScriptRuntimeException("Expected shootable action.")));
            Method("use", 2, 2, a => Bool(ChangeAbility<Use>(Slot(a[1]), Integer(a[2], 0, 127), true)), true);
            Method("stopUse", 2, 2, a => Bool(ChangeAbility<Use>(Slot(a[1]), Integer(a[2], 0, 127), false)), true);
            Method("reload", 2, 2, a => Bool(ChangeAbility<Reload>(Slot(a[1]), Integer(a[2], 0, 127), true)), true);
            Method("aim", 1, 1, a =>
            {
                var start = Boolean(a[1]);
                var ability = (record.Locomotion.ItemAbilities ?? Array.Empty<ItemAbility>()).OfType<Aim>().FirstOrDefault();
                if (ability == null) throw new ScriptRuntimeException("Character has no Aim ability.");
                return Bool(start ? record.Control.StartAbility(ability) : record.Control.StopAbility(ability));
            }, true);
            Method("getItemActions", 2, 2, a => ActionsSnapshot(native.GetCharacterItem(Resolve(a[1]), Slot(a[2]))));
            Method("getItemModules", 3, 3, a => ModuleSnapshot(OwnedAction(a[1], a[2], a[3])));
            Method("configureItemModule", 6, 6, a =>
            {
                var action = OwnedAction(a[1], a[2], a[3]);
                EnsureIdle(action);
                var module = ModuleAt(action, a[4], a[5]);
                ApplyLiveModuleProperties(action, module, a[6]);
                return DynValue.True;
            }, true);
            Method("getModules", 2, 2, a => ModuleSnapshot(ActionAt(a[1], a[2])));
            Method("getModuleProperty", 5, 5, a => CharacterProperties.Get(script, ModuleAt(ActionAt(a[1], a[2]), a[3], a[4]), String(a[5])));
            Method("setModuleProperty", 6, 6, a =>
            {
                var action = ActionAt(a[1], a[2]);
                EnsureIdle(action);
                var module = ModuleAt(action, a[3], a[4]);
                var property = String(a[5]);
                if (property.Equals("Enabled", StringComparison.OrdinalIgnoreCase) || property.Equals("ClipSize", StringComparison.OrdinalIgnoreCase))
                    throw new ScriptRuntimeException("Changing module availability or magazine capacity on an equipped item is not supported.");
                var patch = new Table(script); patch.Set(property, a[6]);
                ApplyLiveModuleProperties(action, module, DynValue.NewTable(patch));
                return DynValue.Nil;
            }, true);
            Method("setUseRate", 3, 3, a =>
            {
                var action = ActionAt(a[1], a[2]); EnsureIdle(action);
                if (!(action is UsableAction usable)) throw new ScriptRuntimeException("Expected usable action.");
                var rate = Bounded(a[3], 0.01f, 3600);
                RecordActionEdit(action, "useRate", DynValue.NewNumber(rate));
                usable.UseRate = rate; return DynValue.Nil;
            }, true);
            Method("setDamage", 3, 3, a =>
            {
                var action = ActionAt(a[1], a[2]); EnsureIdle(action);
                var damage = Bounded(a[3], 0, 1000000);
                var effects = DamageEffects(action).ToArray();
                if (effects.Length == 0) throw new ScriptRuntimeException("No native simple damage impact configured.");
                RecordActionEdit(action, "damage", DynValue.NewNumber(damage));
                foreach (var effect in effects) { effect.UseContextData = false; effect.DamageAmount = damage; }
                return DynValue.Nil;
            }, true);
        }

        private void ApplyLiveModuleProperties(CharacterItemAction action, ActionModule module, DynValue properties)
        {
            var changes = CharacterProperties.Prepare(module.GetType(), properties);
            var original = changes.Select(change => (change.Property, change.Property.GetValue(module))).ToList();
            ApplyModuleProperties(module, properties);
            try { RecordModuleEdit(action, module, properties); }
            catch { CharacterProperties.Apply(module, original); throw; }
        }

        private CharacterItem Equipped(int slot) => native.GetActiveCharacterItem(slot) ?? throw new ScriptRuntimeException("No equipped item in slot.");
        private CharacterItemAction ActionAt(DynValue slot, DynValue action) => Equipped(Slot(slot)).GetItemAction(Integer(action, 0, 127)) ?? throw new ScriptRuntimeException("No such item action.");
        private bool ChangeAbility<T>(int slot, int action, bool start) where T : ItemAbility
        {
            if (start && Equipped(slot).GetItemAction(action) == null) throw new ScriptRuntimeException("No such equipped action.");
            var matching = (record.Locomotion.ItemAbilities ?? Array.Empty<ItemAbility>()).OfType<T>()
                .Where(value => (value.SlotID == slot || value.SlotID == -1) && value.ActionID == action)
                .OrderByDescending(value => value.SlotID == slot).ToArray();
            if (matching.Length == 0) throw new ScriptRuntimeException("No matching native item ability; configure one for this slot and action.");
            var ability = matching[0];
            // A wildcard native ability may operate on multiple slots. Do not silently fire another weapon.
            if (start && ability.SlotID == -1)
                for (var i = 0; i < native.SlotCount; i++)
                    if (i != slot && native.GetActiveCharacterItem(i)?.GetItemAction(action) != null)
                        throw new ScriptRuntimeException("Wildcard ability matches multiple equipped actions. Configure a slot-specific ability.");
            return start ? record.Control.StartAbility(ability) : record.Control.StopAbility(ability);
        }
        private void EnsureIdle(CharacterItemAction action)
        {
            foreach (var ability in record.Locomotion.ItemAbilities ?? Array.Empty<ItemAbility>())
                if (ability != null && ability.IsActive && (ability is Use || ability is Reload) && (ability.SlotID == -1 || ability.SlotID == action.CharacterItem.SlotID))
                    throw new ScriptRuntimeException("Stop using or reloading the item before editing its configuration.");
        }
        private DynValue ActionSnapshot(CharacterItemAction action)
        {
            var table = new Table(script);
            table.Set("id", Num(action.ID)); table.Set("name", DynValue.NewString(action.ActionName ?? ""));
            table.Set("type", DynValue.NewString(action.GetType().Name)); table.Set("equipped", Bool(action.IsEquipped));
            if (action is UsableAction usable) table.Set("useRate", DynValue.NewNumber(usable.UseRate));
            if (action is ShieldAction shield) { table.Set("durability", DynValue.NewNumber(shield.DurabilityValue)); table.Set("absorption", DynValue.NewNumber(shield.AbsorptionFactor)); }
            if (action is ThrowableAction throwable && throwable.MainAmmoModule != null) table.Set("remaining", Num(throwable.RemainingAmmoCount));
            return DynValue.NewTable(table);
        }
        private DynValue WeaponSnapshot(ShootableAction action)
        {
            if (action.MainClipModule == null || action.MainAmmoModule == null) throw new ScriptRuntimeException("Weapon has no enabled ammo or clip module.");
            var table = ActionSnapshot(action).Table;
            table.Set("clipSize", Num(action.ClipSize)); table.Set("clipRemaining", Num(action.ClipRemainingCount));
            table.Set("reserve", Num(action.AmmoRemainingCount)); table.Set("reloading", Bool(action.MainReloaderModule != null && action.IsReloading()));
            return DynValue.NewTable(table);
        }
        private DynValue ModuleSnapshot(CharacterItemAction action)
        {
            var result = new Table(script); var index = 0;
            foreach (var group in action.AllModuleGroups ?? new System.Collections.Generic.List<ActionModuleGroupBase>())
            {
                var entry = new Table(script); var modules = new Table(script); var i = 0;
                entry.Set("id", Num(group.ID)); entry.Set("type", DynValue.NewString(group.GetModuleType().Name));
                foreach (var module in group.BaseModules)
                {
                    if (module == null) continue;
                    var value = new Table(script);
                    value.Set("id", Num(module.ID)); value.Set("type", DynValue.NewString(module.GetType().Name));
                    value.Set("enabled", Bool(module.Enabled)); value.Set("active", Bool(module.IsActive));
                    value.Set("properties", CharacterProperties.List(script, module.GetType()));
                    modules.Set(++i, DynValue.NewTable(value));
                }
                entry.Set("modules", DynValue.NewTable(modules)); result.Set(++index, DynValue.NewTable(entry));
            }
            return DynValue.NewTable(result);
        }
        private static ActionModule ModuleAt(CharacterItemAction action, DynValue group, DynValue module)
        {
            if (action.ModuleGroupsByID == null || !action.ModuleGroupsByID.TryGetValue(Integer(group, 0, int.MaxValue), out var target)) throw new ScriptRuntimeException("Unknown module group.");
            return target.GetBaseModuleByID(Integer(module, 0, int.MaxValue)) ?? throw new ScriptRuntimeException("Unknown module.");
        }
        private static float Bounded(DynValue value, float min, float max)
        {
            var number = Number(value);
            if (number < min || number > max) throw new ScriptRuntimeException("Value is outside the supported range.");
            return number;
        }

    }
}
