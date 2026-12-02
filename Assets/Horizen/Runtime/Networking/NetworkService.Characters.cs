using System;
using System.Linq;
using Horizen.Gameplay;
using Horizen.Networking.Characters;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Character.Abilities.Items;
using Opsive.UltimateCharacterController.Traits;
using Unity.Netcode;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using static Horizen.Networking.Characters.CharacterReplicationCommands;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        /// <summary>Registers explicit server commands and read-only replicated character snapshots.</summary>
        private void RegisterCharacters(Table network)
        {
            var module = new Table(script);
            network.Set("Characters", DynValue.NewTable(module));
            Bind(module, "spawn", 1, 2, a =>
            {
                Server(); var key = String(a[0]);
                if (!prefabs.TryGetValue(key, out var prefab) || prefab.GetComponent<CharacterReplication>() == null || prefab.GetComponent<UltimateCharacterLocomotion>() == null)
                    throw new ArgumentException("Register an authored Stage 12 network character prefab first.");
                return Spawn(key, a.Count == 2 ? Table(a[1]) : new Table(script));
            });
            Bind(module, "getAll", 0, 0, a =>
            {
                Running(); return List(manager.SpawnManager.SpawnedObjects.Values.Where(x => x != null && x.IsSpawned && x.GetComponent<CharacterReplication>() != null).OrderBy(x => x.NetworkObjectId).Select(Wrap));
            });
            Bind(module, "canWrite", 1, 1, a =>
            {
                var entity = entities.Resolve(a[0]);
                var obj = entity.Object.GetComponent<NetworkObject>();
                return DynValue.NewBoolean(!disposed && !cloudConnecting && !(CloudOwnsNetwork && CloudBusy) && obj != null && TryFind(obj.NetworkObjectId, out var current) && current == obj && CanWriteControlled(obj));
            });
            Bind(module, "getSnapshot", 1, 1, a => Snapshot(RequireReplication(Resolve(a[0]))));
            Bind(module, "move", 3, 4, a => DynValue.NewBoolean(Move(Command(a[0]), new Vector2(Input(a[1]), Input(a[2])), a.Count == 4 && Boolean(a[3]))));
            Bind(module, "faceDirection", 2, 3, a => DynValue.NewBoolean(Face(Command(a[0]), StageNineValues.Direction(a[1]), a.Count == 3 ? StageNineValues.Positive(a[2], 3600) : 360)));
            Bind(module, "moveTo", 2, 2, a => DynValue.NewBoolean(Navigate(Command(a[0]), Position(a[1]))));
            Bind(module, "stop", 1, 1, a => { CharacterReplicationCommands.Stop(Command(a[0])); return DynValue.True; });
            Bind(module, "teleport", 2, 3, a =>
            {
                var native = Command(a[0]); var position = Position(a[1]); var rotation = a.Count == 3 ? Rotation(a[2]) : native.transform.rotation; history.Remove(Resolve(a[0])); native.SetPositionAndRotation(position, rotation); return DynValue.True;
            });
            Bind(module, "startAbility", 2, 3, a => DynValue.NewBoolean(AbilityCommand(Command(a[0]), StageNineValues.Integer(a[1], 1, 1024) - 1, a.Count == 3 && Boolean(a[2]), true)));
            Bind(module, "stopAbility", 2, 3, a => DynValue.NewBoolean(AbilityCommand(Command(a[0]), StageNineValues.Integer(a[1], 1, 1024) - 1, a.Count == 3 && Boolean(a[2]), false)));
            Bind(module, "pickup", 3, 5, a => DynValue.NewNumber(Pickup(Command(a[0]), ItemId(a[1]), Amount(a[2]), a.Count >= 4 ? StageNineValues.Integer(a[3], -1, 127) : -1, a.Count == 5 && Boolean(a[4]))));
            Bind(module, "remove", 3, 3, a => DynValue.NewNumber(Remove(Command(a[0]), ItemId(a[1]), Amount(a[2]))));
            Bind(module, "equip", 2, 4, a => DynValue.NewBoolean(EquipControlled(a[0], ItemId(a[1]), a.Count >= 3 ? StageNineValues.Integer(a[2], 0, 127) : 0, true, a.Count == 4 && Boolean(a[3]))));
            Bind(module, "unequip", 2, 4, a => DynValue.NewBoolean(EquipControlled(a[0], ItemId(a[1]), a.Count >= 3 ? StageNineValues.Integer(a[2], 0, 127) : 0, false, a.Count == 4 && Boolean(a[3]))));
            Bind(module, "use", 3, 3, a => DynValue.NewBoolean(Combat<Use>(Command(a[0]), Slot(a[1]), Slot(a[2]), true)));
            Bind(module, "stopUse", 3, 3, a => DynValue.NewBoolean(Combat<Use>(Command(a[0]), Slot(a[1]), Slot(a[2]), false)));
            Bind(module, "reload", 3, 3, a => DynValue.NewBoolean(Combat<Reload>(Command(a[0]), Slot(a[1]), Slot(a[2]), true)));
            Bind(module, "aim", 2, 2, a =>
            {
                var native = Command(a[0]); var ability = (native.ItemAbilities ?? Array.Empty<ItemAbility>()).OfType<Aim>().FirstOrDefault() ?? throw new InvalidOperationException("Missing native Aim ability.");
                return DynValue.NewBoolean(Boolean(a[1]) ? native.TryStartAbility(ability, false) : native.TryStopAbility(ability, false));
            });
            Bind(module, "damage", 2, 2, a => { var health = Health(Command(a[0])); var amount = StageNineValues.Positive(a[1], 1000000); if (!health.IsAlive()) return DynValue.False; health.Damage(amount); return DynValue.True; });
            Bind(module, "heal", 2, 2, a => { var health = Health(Command(a[0])); var amount = StageNineValues.Positive(a[1], 1000000); return DynValue.NewBoolean(health.IsAlive() && health.Heal(amount)); });
            Bind(module, "setAttribute", 3, 3, a => { SetAttribute(Command(a[0]), String(a[1]), Number(a[2])); return DynValue.True; });
            Bind(module, "respawn", 1, 3, a =>
            {
                var native = Command(a[0], false);
                if (Health(native).IsAlive()) throw new InvalidOperationException("Character is not dead.");
                var respawner = native.GetComponent<Respawner>() ?? throw new InvalidOperationException("Missing native Respawner.");
                if (a.Count == 1) respawner.Respawn();
                else respawner.Respawn(Position(a[1]), a.Count == 3 ? Rotation(a[2]) : native.transform.rotation, true);
                return DynValue.True;
            });
        }

        private bool EquipControlled(DynValue handle, uint id, int group, bool active, bool immediate)
        {
            Horizen.Lifetimes.ExecutionPolicy.RequireServerGameplay("Network.Characters.equip");
            Server(); var obj = Resolve(handle);
            return TryGetRecipeSimulation(obj, out var simulation) ? simulation.Record.Inventory.EquipNetworkItem(id, group, active, simulation.Permit, immediate) : Equip(RequireControlledNative(obj), id, group, active, immediate);
        }

        private UltimateCharacterLocomotion Command(DynValue handle, bool active = true)
        {
            Horizen.Lifetimes.ExecutionPolicy.RequireServerGameplay("Network.Characters");
            Server(); return RequireControlledNative(Resolve(handle), active);
        }
        private static int Slot(DynValue value) => StageNineValues.Integer(value, 0, 127);
        private static int Amount(DynValue value) => StageNineValues.Integer(value, 1, 1000000);
        private static float Input(DynValue value)
        {
            var number = Number(value);
            if (number < -1 || number > 1) throw new ArgumentException("Movement input must be -1 to 1.");
            return number;
        }
        private static Vector3 Position(DynValue value)
        {
            var position = Vector(value);
            if (position.sqrMagnitude > 1000000000000f) throw new ArgumentException("Position out of range.");
            return position;
        }
        private static uint ItemId(DynValue value)
        {
            if (value.Type != DataType.Number || double.IsNaN(value.Number) || value.Number < 0 || value.Number > uint.MaxValue || value.Number != Math.Truncate(value.Number)) throw new ArgumentException("Expected native uint item ID.");
            return (uint)value.Number;
        }
        private static CharacterReplication RequireReplication(NetworkObject obj) => obj.GetComponent<CharacterReplication>() ?? throw new ArgumentException("Missing authored CharacterReplication component.");

        private DynValue Snapshot(CharacterReplication bridge)
        {
            var result = new Table(script);
            result.Set("id", Id(bridge.NetworkObjectId));
            result.Set("owner", Id(bridge.OwnerClientId));
            result.Set("serverOwned", DynValue.NewBoolean(bridge.OwnerClientId == NetworkManager.ServerClientId));
            var json = bridge.PublicJson;
            result.Set("ready", DynValue.NewBoolean(!string.IsNullOrEmpty(json)));
            if (!string.IsNullOrEmpty(json))
            {
                var value = JsonUtility.FromJson<CharacterReplication.PublicSnapshot>(json);
                if (value == null || value.schema != 1) throw new InvalidOperationException("Unknown snapshot schema.");
                var state = new Table(script);
                state.Set("unavailable", DynValue.NewBoolean(value.unavailable)); state.Set("overflow", DynValue.NewBoolean(value.overflow));
                state.Set("alive", DynValue.NewBoolean(value.alive)); state.Set("hasHealth", DynValue.NewBoolean(value.hasHealth));
                state.Set("health", DynValue.NewNumber(value.health)); state.Set("maximumHealth", DynValue.NewNumber(value.maximumHealth));
                state.Set("shield", DynValue.NewNumber(value.shield)); state.Set("maximumShield", DynValue.NewNumber(value.maximumShield));
                state.Set("grounded", DynValue.NewBoolean(value.grounded)); state.Set("moving", DynValue.NewBoolean(value.moving));
                state.Set("movementType", DynValue.NewString(value.movementType ?? ""));
                state.Set("firstPerson", DynValue.NewBoolean(value.firstPerson)); state.Set("model", DynValue.NewString(value.model ?? ""));
                state.Set("position", Vector(script, value.position)); state.Set("rotation", Rotation(script, value.rotation)); state.Set("velocity", Vector(script, value.velocity));
                state.Set("abilities", List((value.abilities ?? Array.Empty<CharacterReplication.AbilityState>()).Select(x => Row(("index", DynValue.NewNumber(x.index)), ("type", DynValue.NewString(x.type ?? "")), ("item", DynValue.NewBoolean(x.item))))));
                state.Set("equipped", List((value.equipped ?? Array.Empty<CharacterReplication.EquipmentState>()).Select(x => Row(("slot", DynValue.NewNumber(x.slot)), ("id", DynValue.NewNumber(x.id)), ("animatorItemId", DynValue.NewNumber(x.animatorItemId))))));
                result.Set("public", DynValue.NewTable(state));
            }
            json = bridge.PrivateJson;
            if (!string.IsNullOrEmpty(json))
            {
                var value = JsonUtility.FromJson<CharacterReplication.PrivateSnapshot>(json);
                if (value == null || value.schema != 1) throw new InvalidOperationException("Unknown private snapshot schema.");
                var state = new Table(script);
                state.Set("overflow", DynValue.NewBoolean(value.overflow));
                state.Set("items", List((value.items ?? Array.Empty<CharacterReplication.ItemState>()).Select(x => Row(("id", DynValue.NewNumber(x.id)), ("amount", DynValue.NewNumber(x.amount))))));
                state.Set("attributes", List((value.attributes ?? Array.Empty<CharacterReplication.AttributeState>()).Select(x => Row(("name", DynValue.NewString(x.name ?? "")), ("value", DynValue.NewNumber(x.value)), ("min", DynValue.NewNumber(x.min)), ("max", DynValue.NewNumber(x.max))))));
                state.Set("weapons", List((value.weapons ?? Array.Empty<CharacterReplication.WeaponState>()).Select(x => Row(("slot", DynValue.NewNumber(x.slot)), ("action", DynValue.NewNumber(x.action)), ("clip", DynValue.NewNumber(x.clip)), ("capacity", DynValue.NewNumber(x.capacity)), ("reserve", DynValue.NewNumber(x.reserve)), ("reloading", DynValue.NewBoolean(x.reloading))))));
                result.Set("private", DynValue.NewTable(state));
            }
            return DynValue.NewTable(result);
        }
        private DynValue Row(params (string Name, DynValue Value)[] values)
        {
            var row = new Table(script); foreach (var value in values) row.Set(value.Name, value.Value); return DynValue.NewTable(row);
        }
        private void PollCharacter(Entry entry)
        {
            if (entry.Object == null || !entry.Object.IsSpawned || Time.unscaledTimeAsDouble < entry.NextSnapshotPoll) return;
            entry.NextSnapshotPoll = Time.unscaledTimeAsDouble + 0.1;
            var bridge = entry.Object.GetComponent<CharacterReplication>();
            if (bridge == null || !bridge.IsSpawned) return;
            bridge.Sample();
            var visible = bridge.PublicJson; var detail = bridge.PrivateJson;
            if (entry.PublicSnapshot == visible && entry.PrivateSnapshot == detail) return;
            entry.PublicSnapshot = visible; entry.PrivateSnapshot = detail;
            if (!string.IsNullOrEmpty(visible)) Emit("network.characterStateChanged", Snapshot(bridge));
        }
    }
}
