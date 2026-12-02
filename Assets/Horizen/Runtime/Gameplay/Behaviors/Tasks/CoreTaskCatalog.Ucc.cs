using System;
using System.Linq;
using Horizen.Characters;
using Horizen.Networking;
using Horizen.Networking.Characters;
using Opsive.Shared.StateSystem;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Character.Abilities;
using Opsive.UltimateCharacterController.Character.Abilities.Items;
using Opsive.UltimateCharacterController.Inventory;
using Opsive.UltimateCharacterController.Traits;
using UnityEngine;
using NativeEvents = Opsive.Shared.Events.EventHandler;
using Status = Unity.Behavior.Node.Status;

namespace Horizen.Gameplay.Behaviors.Tasks
{
    internal static partial class CoreTaskCatalog
    {
        private const string UccPrefix = "UCC/";
        private static readonly (string, Type) AbilityArgument = ("ability", typeof(string));
        private static readonly (string, Type) StartArgument = ("start", typeof(bool));
        private static readonly (string, Type) SlotArgument = ("slot", typeof(int));
        private static readonly (string, Type) ActionArgument = ("action", typeof(int));
        private static readonly (string, Type) AmountArgument = ("amount", typeof(float));
        private static readonly (string, Type) ItemArgument = ("itemId", typeof(int));
        private static readonly (string, Type) GroupArgument = ("group", typeof(int));

        /// <summary>Adapts the UCC integration tasks without referencing Behavior Designer.</summary>
        private static void RegisterUcc()
        {
            Add(UccPrefix + "Damage", null, n =>
            {
                var health = CharacterReplicationCommands.Health(Character(n, true).Locomotion);
                if (!health.IsAlive()) return Status.Failure;
                health.Damage(Positive(n.Arg<float>(1)));
                return Status.Success;
            }, TargetArgument, AmountArgument);
            Add(UccPrefix + "Heal", null, n =>
            {
                var health = CharacterReplicationCommands.Health(Character(n, true).Locomotion);
                return Test(health.IsAlive() && health.Heal(Positive(n.Arg<float>(1))));
            }, TargetArgument, AmountArgument);
            Add(UccPrefix + "IsAlive", null, n => Test(CharacterReplicationCommands.Health(Character(n).Locomotion).IsAlive()), TargetArgument);
            Add(UccPrefix + "HasTakenDamage", null, n => Test(Character(n).Entity.Object.GetComponent<BehaviorSignalRelay>()?.ConsumeDamage() == true), TargetArgument);
            Add(UccPrefix + "GetAttributeValue", typeof(float), n =>
            {
                var attr = Character(n).Locomotion.GetComponent<AttributeManager>()?.GetAttribute(n.Arg<string>(1));
                return attr == null ? Status.Failure : n.Store(attr.Value);
            }, TargetArgument, ("name", typeof(string)));
            Add(UccPrefix + "GetItemIdentifierAmount", typeof(int), n => n.Store(ItemAmount(Character(n).Locomotion, n.Arg<int>(1))), TargetArgument, ItemArgument);
            Add(UccPrefix + "IsAbilityActive", null, n => Test(Character(n).Control.FindAbility(n.Arg<string>(1))?.IsActive == true), TargetArgument, AbilityArgument);
            Add(UccPrefix + "IsEffectActive", null, n => Test(Character(n).Control.FindEffect(n.Arg<string>(1))?.IsActive == true), TargetArgument, ("effect", typeof(string)));
            Add(UccPrefix + "StartStopAbility", null, n =>
            {
                var control = Character(n, true).Control;
                var ability = control.FindAbility(n.Arg<string>(1));
                if (ability == null || ability is Horizen.Characters.Control.ScriptMovementAbility) return Status.Failure;
                return Test(n.Arg<bool>(2) ? ability.IsActive || control.StartAbility(ability) : !ability.IsActive || control.StopAbility(ability));
            }, TargetArgument, AbilityArgument, StartArgument);
            Add(UccPrefix + "StartStopEffect", null, n =>
            {
                var control = Character(n, true).Control;
                var effect = control.FindEffect(n.Arg<string>(1));
                if (effect == null) return Status.Failure;
                return Test(n.Arg<bool>(2) ? effect.IsActive || control.StartEffect(effect) : !effect.IsActive || control.StopEffect(effect));
            }, TargetArgument, ("effect", typeof(string)), StartArgument);
            Add(UccPrefix + "SetAimTarget", null, n =>
            {
                var character = Character(n, true);
                if (character.Controller == "player") return Status.Failure;
                var source = character.Locomotion.GetComponent<LocalLookSource>();
                if (source == null) return Status.Failure;
                var target = n.Arg<GameObject>(1);
                source.Target = target == null ? null : target.transform;
                return Status.Success;
            }, TargetArgument, ("subject", typeof(GameObject)));
            Add(UccPrefix + "SetState", null, n => Done(() => StateManager.SetState(Character(n, true).Entity.Object, n.Arg<string>(1), n.Arg<bool>(2))), TargetArgument, ("state", typeof(string)), ("active", typeof(bool)));
            Add(UccPrefix + "ExecuteEvent", null, n =>
            {
                var root = Character(n, true).Entity.Object;
                var name = n.Arg<string>(1);
                // Arbitrary UCC lifecycle/authority events are not safe to synthesize from a graph.
                if (!name.StartsWith("Horizen.", StringComparison.Ordinal) || name.Length > 128) return Status.Failure;
                NativeEvents.ExecuteEvent(root, name);
                return Status.Success;
            }, TargetArgument, ("name", typeof(string)));
            Add(UccPrefix + "StartEquipUnequip", null, n =>
            {
                var native = Character(n, true).Locomotion;
                CharacterReplicationCommands.Inventory(native);
                var manager = native.GetComponent<ItemSetManager>();
                var group = n.Arg<int>(1); var index = n.Arg<int>(2);
                if (group < 0 || group >= manager.CategoryCount || index < -1) return Status.Failure;
                manager.UpdateItemSets();
                if (index == -1)
                {
                    var active = manager.GetActiveItemSet(group);
                    return Test(active == null || active.EquipUnequip != null && active.EquipUnequip.StartEquipUnequip(-1, false, n.Arg<bool>(3)));
                }
                var set = manager.GetItemSet(index, group);
                return Test(set != null && set.EquipUnequip != null && set.Enabled && set.IsValid && set.CanSwitchTo && (set.Active || set.EquipUnequip.StartEquipUnequip(index, false, n.Arg<bool>(3))));
            }, TargetArgument, GroupArgument, ("index", typeof(int)), ("immediate", typeof(bool)));
            Add(UccPrefix + "StartItemSetAbility", null, n =>
            {
                var character = Character(n, true);
                var id = n.Arg<int>(2);
                if (id < 0) return Status.Failure;
                var ability = character.Control.Abilities().OfType<ItemSetAbilityBase>().FirstOrDefault(a => a.GetType().Name == n.Arg<string>(1) && a.ItemSetCategoryID == (uint)id);
                return Test(ability != null && (ability.IsActive || character.Control.StartAbility(ability)));
            }, TargetArgument, AbilityArgument, ("categoryId", typeof(int)));
            Add(UccPrefix + "StartStopInteract", null, n =>
            {
                var character = Character(n, true);
                var interact = character.Control.FindAbility("Interact") as Interact;
                if (interact == null) return Status.Failure;
                if (!n.Arg<bool>(2)) return Test(!interact.IsActive || character.Control.StopAbility(interact));
                var subject = n.Arg<GameObject>(1);
                if (subject == null) return Status.Failure;
                NetworkAuthority.RequireLocalHierarchy(subject);
                if (interact.IsActive) return Status.Failure;
                interact.Interactable = subject.GetComponent<Interactable>();
                return Test(interact.Interactable != null && character.Control.StartAbility(interact));
            }, TargetArgument, ("subject", typeof(GameObject)), StartArgument);
            Add(UccPrefix + "StartStopUse", null, n => Test(CharacterReplicationCommands.Combat<Use>(Character(n, true).Locomotion, n.Arg<int>(1), n.Arg<int>(2), n.Arg<bool>(3))), TargetArgument, SlotArgument, ActionArgument, StartArgument);
            Add(UccPrefix + "Reload", null, n => Test(CharacterReplicationCommands.Combat<Reload>(Character(n, true).Locomotion, n.Arg<int>(1), n.Arg<int>(2), true)), TargetArgument, SlotArgument, ActionArgument);
        }

        private static CharacterService.Record Character(CoreTaskNode n, bool mutate = false, int index = 0)
        {
            var target = n.Arg<GameObject>(index);
            if (target == null || n.Relay == null || !n.Relay.Live) throw new InvalidOperationException("Missing live behavior target.");
            var record = n.Relay.Characters.FindNative(target) ?? throw new InvalidOperationException("Expected a registered UCC character.");
            if (mutate)
            {
                NetworkAuthority.RequireLocalHierarchy(target);
                record.Control.Check(true);
            }
            return record;
        }

        private static CharacterService.Record SelfCharacter(CoreTaskNode n, bool mutate = false)
        {
            var character = n.Relay?.Characters.FindNative(n.Actor) ?? throw new InvalidOperationException("Expected a registered UCC agent.");
            if (mutate)
            {
                NetworkAuthority.RequireLocalHierarchy(character.Entity.Object);
                character.Control.Check(true);
                if (character.Controller == "player") throw new InvalidOperationException("AI combat cannot control a player character.");
            }
            return character;
        }

        private static float Positive(float amount)
        {
            if (!(amount > 0 && amount <= 1000000)) throw new ArgumentException("Invalid positive amount.");
            return amount;
        }

        private static int ItemAmount(UltimateCharacterLocomotion native, int id)
        {
            if (id < 0) throw new ArgumentException("Invalid item ID.");
            var inventory = CharacterReplicationCommands.Inventory(native);
            var item = native.GetComponent<ItemSetManager>().ItemCollection?.GetItemType((uint)id);
            if (item == null) throw new ArgumentException("Unknown collection item ID.");
            return inventory.GetItemIdentifierAmount(item);
        }
    }
}
