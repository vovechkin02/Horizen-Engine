using System;
using System.Linq;
using Horizen.Networking.Characters;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Character.Abilities;
using Opsive.UltimateCharacterController.Character.Abilities.Items;
using Opsive.UltimateCharacterController.Traits;
using Opsive.UltimateCharacterController.Inventory;
using UnityEngine;
using Status = Unity.Behavior.Node.Status;

namespace Horizen.Gameplay.Behaviors.Tasks
{
    internal static partial class CoreTaskCatalog
    {
        /// <summary>Network graphs may use only qualified task families, not arbitrary generic component mutation.</summary>
        internal static bool NetworkAllowed(string name)
        {
            if (name.StartsWith("Conditionals/Reflection/", StringComparison.Ordinal)) return false;
            if (name.StartsWith("Movement/", StringComparison.Ordinal) || name.StartsWith("Deathmatch/", StringComparison.Ordinal) || name.StartsWith("UCC/", StringComparison.Ordinal)) return true;
            if (name.StartsWith("Unity/Math/", StringComparison.Ordinal) || name.StartsWith("Unity/Vector", StringComparison.Ordinal) || name.StartsWith("Unity/Quaternion/", StringComparison.Ordinal) || name.StartsWith("Unity/String/", StringComparison.Ordinal) || name.StartsWith("Unity/SharedVariables/", StringComparison.Ordinal) || name.StartsWith("Conditionals/", StringComparison.Ordinal)) return true;
            return name == "Actions/Idle" || name == "Actions/SendEvent" || name == "Actions/StartBehaviorTree" || name == "Actions/StopBehaviorTree" || name == "Actions/RestartBehaviorTree" || name == "Actions/PerformInterruption" || name.StartsWith("Unity/Physics", StringComparison.Ordinal) || name.StartsWith("Unity/Transform/Get", StringComparison.Ordinal) || name.StartsWith("Unity/Time/Get", StringComparison.Ordinal);
        }

        private static UltimateCharacterLocomotion NativeSelf(CoreTaskNode node, bool mutate = false)
        {
            if (!node.Relay.ServerMode) return SelfCharacter(node, mutate).Locomotion;
            if (!node.Relay.CanExecute) throw new InvalidOperationException("NPC authority expired.");
            return node.Actor.GetComponent<UltimateCharacterLocomotion>() ?? throw new InvalidOperationException("Missing native NPC.");
        }
        private static Ability NativeAbility(UltimateCharacterLocomotion native, string name)
        {
            var matches = (native.Abilities ?? Array.Empty<Ability>()).Concat(native.ItemAbilities ?? Array.Empty<ItemAbility>()).Where(a => a != null && (a.GetType().Name == name || a.GetType().FullName == name)).Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }
        private static bool SetSelfAbility(CoreTaskNode node, string name, bool start)
        {
            if (!node.Relay.ServerMode)
            {
                var control = SelfCharacter(node, true).Control;
                var ability = control.FindAbility(name);
                return ability != null && ability is not Horizen.Characters.Control.ScriptMovementAbility && (start ? ability.IsActive || control.StartAbility(ability) : !ability.IsActive || control.StopAbility(ability));
            }
            return SetNativeAbility(NativeSelf(node, true), name, start);
        }
        private static bool SetNativeAbility(UltimateCharacterLocomotion native, string name, bool start)
        {
            var ability = NativeAbility(native, name);
            if (ability == null || ability is Horizen.Characters.Control.ScriptMovementAbility || ability is Opsive.UltimateCharacterController.Character.Abilities.AI.NavMeshAgentMovement) return false;
            return start ? ability.IsActive || (ability is ItemAbility item ? native.TryStartAbility(item, false) : native.TryStartAbility(ability)) : !ability.IsActive || native.TryStopAbility(ability, false);
        }

        /// <summary>Explicit native subset. Read other characters, but mutate only this server-owned NPC.</summary>
        internal static Status ExecuteNetworkUcc(CoreTaskNode node)
        {
            var target = node.Arg<GameObject>(0);
            if (target == null) return Status.Failure;
            var native = target.GetComponent<UltimateCharacterLocomotion>();
            if (native == null) return Status.Failure;
            switch (node.Operation)
            {
                case "UCC/IsAlive": return Test(CharacterReplicationCommands.Health(native).IsAlive());
                case "UCC/HasTakenDamage": return Test(target == node.Actor && node.Relay.ConsumeDamage());
                case "UCC/GetAttributeValue":
                    var attribute = target.GetComponent<AttributeManager>()?.GetAttribute(node.Arg<string>(1));
                    return attribute == null ? Status.Failure : node.Store(attribute.Value);
                case "UCC/GetItemIdentifierAmount": return node.Store(ItemAmount(native, node.Arg<int>(1)));
                case "UCC/IsAbilityActive": return Test(NativeAbility(native, node.Arg<string>(1))?.IsActive == true);
                case "UCC/IsEffectActive": return Test(native.Effects != null && native.Effects.Any(e => e != null && e.GetType().Name == node.Arg<string>(1) && e.IsActive));
            }
            if (target != node.Actor || !node.Relay.CanExecute || !native.isActiveAndEnabled) return Status.Failure;
            switch (node.Operation)
            {
                case "UCC/Damage":
                    var health = CharacterReplicationCommands.Health(native);
                    if (!health.IsAlive()) return Status.Failure;
                    health.Damage(Positive(node.Arg<float>(1))); return Status.Success;
                case "UCC/Heal":
                    var healing = CharacterReplicationCommands.Health(native);
                    return Test(healing.IsAlive() && healing.Heal(Positive(node.Arg<float>(1))));
                case "UCC/StartStopAbility": return Test(SetNativeAbility(native, node.Arg<string>(1), node.Arg<bool>(2)));
                case "UCC/StartEquipUnequip":
                    CharacterReplicationCommands.Inventory(native);
                    var manager = native.GetComponent<ItemSetManager>();
                    var group = node.Arg<int>(1); var index = node.Arg<int>(2);
                    if (group < 0 || group >= manager.CategoryCount || index < -1) return Status.Failure;
                    manager.UpdateItemSets();
                    if (index == -1)
                    {
                        var active = manager.GetActiveItemSet(group);
                        return Test(active == null || active.EquipUnequip != null && active.EquipUnequip.StartEquipUnequip(-1, false, node.Arg<bool>(3)));
                    }
                    var set = manager.GetItemSet(index, group);
                    return Test(set != null && set.EquipUnequip != null && set.Enabled && set.IsValid && set.CanSwitchTo && (set.Active || set.EquipUnequip.StartEquipUnequip(index, false, node.Arg<bool>(3))));
                case "UCC/StartStopUse": return Test(CharacterReplicationCommands.Combat<Use>(native, node.Arg<int>(1), node.Arg<int>(2), node.Arg<bool>(3)));
                case "UCC/Reload": return Test(CharacterReplicationCommands.Combat<Reload>(native, node.Arg<int>(1), node.Arg<int>(2), true));
                case "UCC/SetAimTarget":
                    var source = native.GetComponent<LocalLookSource>();
                    if (source == null) return Status.Failure;
                    var subject = node.Arg<GameObject>(1); source.Target = subject == null ? null : subject.transform; return Status.Success;
                default: return Status.Failure;
            }
        }
    }
}
