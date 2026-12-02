using System;
using System.Linq;
using Horizen.Characters.Control;
using GreedyVox.NetCode;
using GreedyVox.NetCode.Character;
using Opsive.Shared.Networking;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Character.Abilities;
using Opsive.UltimateCharacterController.Character.Abilities.AI;
using Opsive.UltimateCharacterController.Character.Abilities.Items;
using Opsive.UltimateCharacterController.Inventory;
using Opsive.UltimateCharacterController.Traits;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace Horizen.Networking.Characters
{
    /// <summary>Server-owned native character commands. No client-callable RPC or dynamic index changes.</summary>
    internal static class CharacterReplicationCommands
    {
        internal static bool CanWrite(NetworkObject obj, NetworkManager manager)
        {
            if (obj == null || manager == null || !manager.IsServer || !manager.IsListening || manager.ShutdownInProgress || !obj.IsSpawned || !obj.IsOwner || obj.OwnerClientId != NetworkManager.ServerClientId) return false;
            if (!obj.TryGetComponent<CharacterReplication>(out var bridge) || !bridge.Ready) return false;
#if ULTIMATE_CHARACTER_CONTROLLER_MULTIPLAYER
            var authority = obj.GetComponent<NetCodeInfo>() as INetworkInfo;
            return authority != null && authority.HasAuthority() && obj.GetComponent<NetCodeCharacter>() != null;
#else
            return false;
#endif
        }

        internal static UltimateCharacterLocomotion Require(NetworkObject obj, NetworkManager manager, bool active = true)
        {
            if (!CanWrite(obj, manager)) throw new InvalidOperationException("A ready server-owned UCC character with CharacterReplication is required.");
            var locomotion = obj.GetComponent<UltimateCharacterLocomotion>();
            if (active && !locomotion.isActiveAndEnabled) throw new InvalidOperationException("Character locomotion is inactive.");
            return locomotion;
        }

        internal static bool Move(UltimateCharacterLocomotion native, Vector2 input, bool world)
        {
            var movement = Movement(native);
            StopNavigation(native);
            movement.RequestedInput = Vector2.ClampMagnitude(input, 1); movement.WorldSpace = world;
            if (movement.IsActive || native.TryStartAbility(movement)) return true;
            movement.RequestedInput = Vector2.zero; return false;
        }

        internal static bool Face(UltimateCharacterLocomotion native, Vector3 direction, float rate)
        {
            var movement = Movement(native);
            StopNavigation(native);
            movement.Facing = direction; movement.TurnRate = rate;
            if (movement.IsActive || native.TryStartAbility(movement)) return true;
            movement.Facing = null; return false;
        }

        private static ScriptMovementAbility Movement(UltimateCharacterLocomotion native)
        {
            if (native.GetComponent<UltimateCharacterLocomotionHandler>() != null || native.LookSource == null)
                throw new InvalidOperationException("Scripted movement requires a preconfigured AI/Lua character with a look source.");
            var movement = native.GetAbility<ScriptMovementAbility>();
            if (movement == null || !movement.Enabled || movement.StartType != Ability.AbilityStartType.Manual || movement.StopType != Ability.AbilityStopType.Manual)
                throw new InvalidOperationException("Author ScriptMovementAbility with manual start/stop before registering the prefab.");
            return movement;
        }

        internal static void Stop(UltimateCharacterLocomotion native)
        {
            var movement = native.GetAbility<ScriptMovementAbility>();
            if (movement != null)
            {
                movement.RequestedInput = Vector2.zero; movement.Facing = null;
                if (movement.IsActive && !native.TryStopAbility(movement, true)) throw new InvalidOperationException("Scripted movement refused to stop.");
            }
            StopNavigation(native);
        }

        private static void StopNavigation(UltimateCharacterLocomotion native)
        {
            var navigation = native.GetAbility<NavMeshAgentMovement>();
            if (navigation != null && navigation.IsActive && !native.TryStopAbility(navigation, true)) throw new InvalidOperationException("Navigation refused to stop.");
            var agent = native.GetComponent<NavMeshAgent>();
            if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh) { agent.isStopped = true; agent.ResetPath(); }
        }

        internal static bool Navigate(UltimateCharacterLocomotion native, Vector3 destination)
        {
            if (native.GetComponent<UltimateCharacterLocomotionHandler>() != null) throw new InvalidOperationException("Navigation requires an AI character.");
            var navigation = native.GetAbility<NavMeshAgentMovement>(); var agent = native.GetComponent<NavMeshAgent>();
            if (navigation == null || agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh) throw new InvalidOperationException("An initialized agent on a baked NavMesh is required.");
            Stop(native); agent.isStopped = false;
            if (navigation.SetDestination(destination) && navigation.IsActive) return true;
            StopNavigation(native); return false;
        }

        internal static bool AbilityCommand(UltimateCharacterLocomotion native, int index, bool item, bool start)
        {
            var group = item ? (Ability[])native.ItemAbilities : native.Abilities;
            if (group == null || index < 0 || index >= group.Length || group[index] == null || group[index] is ScriptMovementAbility)
                throw new ArgumentException("Invalid authored ability index.");
            var ability = group[index];
            // Item abilities are driven through their authored configuration; only request native start/stop.
            return start ? (ability is ItemAbility itemAbility ? native.TryStartAbility(itemAbility, false) : native.TryStartAbility(ability)) : native.TryStopAbility(ability, false);
        }

        internal static InventoryBase Inventory(UltimateCharacterLocomotion native)
        {
            var inventory = native.GetComponent<InventoryBase>();
            var manager = native.GetComponent<ItemSetManager>();
            if (inventory == null || manager == null || !manager.Initialized || !inventory.isActiveAndEnabled) throw new InvalidOperationException("Missing initialized native inventory.");
            return inventory;
        }

        private static ItemType Definition(UltimateCharacterLocomotion native, uint id)
        {
            var item = native.GetComponent<ItemSetManager>().ItemCollection?.GetItemType(id);
            return item != null ? item : throw new ArgumentException("Unknown authored collection item ID.");
        }

        internal static int Pickup(UltimateCharacterLocomotion native, uint id, int amount, int slot, bool equip)
        {
            var inventory = Inventory(native); var item = Definition(native, id);
            if (slot < -1 || slot >= inventory.SlotCount) throw new ArgumentException("Invalid native slot.");
            foreach (var prefab in item.Prefabs ?? Array.Empty<GameObject>())
            {
                if (prefab == null || !prefab.TryGetComponent<Opsive.UltimateCharacterController.Items.CharacterItem>(out var component) || component.SlotID < 0 || component.SlotID >= inventory.SlotCount || NetworkAuthority.IsNetworked(prefab))
                    throw new ArgumentException("Invalid authored character item prefab.");
            }
            amount = (int)Math.Max(0L, Math.Min(amount, (long)item.Capacity - inventory.GetItemIdentifierAmount(item)));
            return amount == 0 ? 0 : inventory.PickupItem(item, slot, amount, true, equip, true, item.Prefabs != null && item.Prefabs.Length > 0);
        }

        internal static int Remove(UltimateCharacterLocomotion native, uint id, int amount)
        {
            var inventory = Inventory(native); var item = Definition(native, id);
            var removable = Math.Min(amount, inventory.GetItemIdentifierAmount(item));
            return removable > 0 ? inventory.RemoveItemIdentifierAmount(item, removable) : 0;
        }

        internal static bool Equip(UltimateCharacterLocomotion native, uint id, int group, bool equip, bool immediate)
        {
            Inventory(native); var manager = native.GetComponent<ItemSetManager>();
            if (group < 0 || group >= manager.CategoryCount) throw new ArgumentException("Invalid native group.");
            manager.UpdateItemSets(); var set = manager.GetItemSet(Definition(native, id), group, true);
            if (set == null || set.EquipUnequip == null || !set.Enabled || !set.IsValid || (equip && !set.CanSwitchTo)) return false;
            return set.Active == equip || set.EquipUnequip.StartEquipUnequip(equip ? set.Index : -1, false, immediate);
        }

        internal static bool Combat<T>(UltimateCharacterLocomotion native, int slot, int action, bool start) where T : ItemAbility
        {
            var ability = ResolveCombatAbility(native, slot, action, typeof(T), start);
            return start ? native.TryStartAbility(ability, false) : native.TryStopAbility(ability, false);
        }

        /// <summary>Resolve one authored item ability with explicit slot preference and wildcard ambiguity rejection.</summary>
        internal static ItemAbility ResolveCombatAbility(UltimateCharacterLocomotion native, int slot, int action, Type type, bool start = true)
        {
            var inventory = Inventory(native);
            if (slot < 0 || slot >= inventory.SlotCount) throw new ArgumentException("Invalid slot.");
            if (start && inventory.GetActiveCharacterItem(slot)?.GetItemAction(action) == null) throw new ArgumentException("No equipped action.");
            var abilities = (native.ItemAbilities ?? Array.Empty<ItemAbility>()).Where(a => a != null && type.IsInstanceOfType(a) && a.ActionID == action && (a.SlotID == slot || a.SlotID == -1)).ToArray();
            var exact = abilities.Where(a => a.SlotID == slot).ToArray();
            var candidates = exact.Length > 0 ? exact : abilities;
            if (candidates.Length != 1) throw new InvalidOperationException("Missing or ambiguous authored combat ability.");
            var ability = candidates[0];
            if (start && ability.SlotID == -1)
                for (var i = 0; i < inventory.SlotCount; i++)
                    if (i != slot && inventory.GetActiveCharacterItem(i)?.GetItemAction(action) != null) throw new InvalidOperationException("Ambiguous wildcard action.");
            return ability;
        }

        internal static Health Health(UltimateCharacterLocomotion native) => native.GetComponent<Health>() ?? throw new InvalidOperationException("Missing native health.");

        internal static void SetAttribute(UltimateCharacterLocomotion native, string name, float value)
        {
            var attribute = native.GetComponent<AttributeManager>()?.GetAttribute(name) ?? throw new ArgumentException("Unknown attribute.");
            var health = native.GetComponent<Health>();
            if (health != null && (attribute == health.HealthAttribute || attribute == health.ShieldAttribute)) throw new InvalidOperationException("Use health commands for native health and shield values.");
            attribute.Value = Mathf.Clamp(value, attribute.MinValue, attribute.MaxValue);
        }
    }
}
