using System;
using System.Linq;
using Horizen.Networking.Inventory;
using Horizen.Networking.Characters;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Inventory;
using Unity.Netcode;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        /// <summary>Manages authored replicated stack pickups using the canonical native inventory.</summary>
        private void RegisterLoot(Table network)
        {
            var module = new Table(script);
            network.Set("Loot", DynValue.NewTable(module));
            Bind(module, "spawn", 4, 4, a => SpawnLoot(String(a[0]), ItemId(a[1]), Amount(a[2]), Table(a[3])));
            Bind(module, "get", 1, 1, a => LootSnapshot(Resolve(a[0])));
            Bind(module, "getAll", 0, 0, a =>
            {
                Running();
                return List(manager.SpawnManager.SpawnedObjects.Values.Where(o => o != null && o.IsSpawned && o.TryGetComponent<NetworkLoot>(out var loot) && loot.Ready).OrderBy(o => o.NetworkObjectId).Select(Wrap));
            });
            Bind(module, "collect", 3, 3, a => { Horizen.Lifetimes.ExecutionPolicy.RequireServerGameplay("Network.Loot.collect"); return CollectLoot(Resolve(a[0]), Resolve(a[1]), Gameplay.StageNineValues.Positive(a[2], 20)); });
            Bind(module, "drop", 5, 5, a => { Horizen.Lifetimes.ExecutionPolicy.RequireServerGameplay("Network.Loot.drop"); return DropLoot(Resolve(a[0]), String(a[1]), ItemId(a[2]), Amount(a[3]), Table(a[4])); });
        }

        private static NetworkLoot RequireLoot(NetworkObject obj)
        {
            var loot = obj.GetComponent<NetworkLoot>();
            if (loot == null || !loot.Ready || obj.OwnerClientId != NetworkManager.ServerClientId) throw new ArgumentException("Expected a live server-owned network loot object.");
            return loot;
        }

        private DynValue LootSnapshot(NetworkObject obj)
        {
            var loot = RequireLoot(obj);
            return Row(("id", Id(obj.NetworkObjectId)), ("itemId", DynValue.NewNumber(loot.ItemId)), ("amount", DynValue.NewNumber(loot.Amount)));
        }

        private DynValue SpawnLoot(string key, uint id, int amount, Table options)
        {
            Server(); RequireVariableSession();
            if (!prefabs.TryGetValue(key, out var prefab) || prefab.GetComponent<NetworkLoot>() == null || prefab.GetComponent<UltimateCharacterLocomotion>() != null || prefab.GetComponentInChildren<Opsive.UltimateCharacterController.Objects.CharacterAssist.ObjectPickup>(true) != null)
                throw new ArgumentException("Register an authored NetworkLoot prefab without a competing native automatic pickup.");
            if (!options.Get("owner").IsNil() || !options.Get("player").IsNil()) throw new ArgumentException("Loot is always server-owned and is never a player object.");
            var handle = Spawn(key, options, true);
            var obj = Resolve(handle);
            try { obj.GetComponent<NetworkLoot>().Set(id, amount); return handle; }
            catch { if (obj.IsSpawned) obj.Despawn(true); throw; }
        }

        private static ItemType StackDefinition(UltimateCharacterLocomotion native, uint id)
        {
            var item = native.GetComponent<ItemSetManager>()?.ItemCollection?.GetItemType(id);
            if (item == null || item.Prefabs != null && item.Prefabs.Length != 0) throw new InvalidOperationException("Network loot is limited to canonical stack-only items; action-bearing equipment requires state transfer.");
            return item;
        }

        internal bool CollectTacticalLoot(GameObject actor, GameObject target, float radius)
        {
            if (!CanControlBehavior(actor) || target == null || radius <= 0 || radius > 20) return false;
            var obj = target.GetComponent<NetworkObject>();
            if (obj == null || !obj.IsSpawned || !TryFind(obj.NetworkObjectId, out var current) || current != obj) return false;
            return CollectLoot(ResolveBehaviorActor(actor), obj, radius).Number > 0;
        }

        private DynValue CollectLoot(NetworkObject character, NetworkObject pickup, float radius)
        {
            Server(); RequireVariableSession();
            if (sceneChange != null || sceneFault) throw new InvalidOperationException("Scene synchronization prevents collection.");
            var native = RequireControlledNative(character);
            var loot = RequireLoot(pickup);
            if ((native.transform.position - pickup.transform.position).sqrMagnitude > radius * radius) throw new InvalidOperationException("Loot is outside collection range.");
            var inventory = CharacterReplicationCommands.Inventory(native);
            var item = StackDefinition(native, loot.ItemId);
            var before = inventory.GetItemIdentifierAmount(item);
            var requested = (int)Math.Max(0L, Math.Min(loot.Amount, (long)item.Capacity - before));
            if (requested == 0) return DynValue.NewNumber(0);
            // Native inventory is the source of truth. Only the amount actually added is consumed.
            CharacterReplicationCommands.Pickup(native, item.ID, requested, -1, false);
            var collected = inventory.GetItemIdentifierAmount(item) - before;
            if (collected < 0 || collected > requested) throw new InvalidOperationException("Native inventory changed unexpectedly; inspect the server state.");
            if (collected == 0) return DynValue.NewNumber(0);
            loot.Set(item.ID, loot.Amount - collected);
            if (loot.Amount == 0) pickup.Despawn(true);
            return DynValue.NewNumber(collected);
        }

        private DynValue DropLoot(NetworkObject character, string key, uint id, int amount, Table options)
        {
            Server(); RequireVariableSession();
            var native = RequireControlledNative(character);
            var inventory = CharacterReplicationCommands.Inventory(native);
            var item = StackDefinition(native, id);
            if (inventory.GetItemIdentifierAmount(item) < amount) throw new InvalidOperationException("Insufficient inventory quantity.");
            if (!options.Get("position").IsNil() && (Position(options.Get("position")) - native.transform.position).sqrMagnitude > 25) throw new ArgumentException("Drop must be within five metres of the character.");
            var copy = new Table(script);
            foreach (var pair in options.Pairs) copy.Set(pair.Key, pair.Value);
            if (copy.Get("position").IsNil()) copy.Set("position", Vector(script, native.transform.position));
            var handle = SpawnLoot(key, id, amount, copy);
            var obj = Resolve(handle);
            var before = inventory.GetItemIdentifierAmount(item);
            try
            {
                CharacterReplicationCommands.Remove(native, id, amount);
                var removed = before - inventory.GetItemIdentifierAmount(item);
                if (removed != amount) throw new InvalidOperationException("Native inventory did not remove the requested stack.");
                return handle;
            }
            catch
            {
                if (obj.IsSpawned) obj.Despawn(true);
                var removed = before - inventory.GetItemIdentifierAmount(item);
                if (removed > 0) CharacterReplicationCommands.Pickup(native, id, removed, -1, false);
                throw;
            }
        }
    }
}
