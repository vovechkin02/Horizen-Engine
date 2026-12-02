using System;
using System.Linq;
using Horizen.Networking.Characters;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Character.Abilities;
using Opsive.UltimateCharacterController.Character.Abilities.Items;
using Opsive.UltimateCharacterController.Items.Actions;
using Horizen.Networking.Scripting;
using Unity.Netcode;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using Kind = Horizen.Networking.Scripting.NetworkWireCodec.Kind;
using Packet = Horizen.Networking.Scripting.NetworkWireCodec.Packet;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        private ulong localCommandSequence, localResultSequence, localStateSequence;
        private DynValue localControlState = DynValue.Nil;
        private double nextLocalCommand;

        private void RegisterIntents(Table module)
        {
            Bind(module, "validatePolicy", 1, 1, a => { ControlIntentPolicy.Parse(Table(a[0])); return DynValue.True; });
            Bind(module, "input", 1, 1, a =>
            {
                var options = Table(a[0]); ControlIntentPolicy.Keys(options, "horizontal", "forward", "look", "aim", "use");
                ValidateHeld(options);
                return SendControl(Input(options.Get("horizontal")), Input(options.Get("forward")), options.Get("look").IsNil() ? (Vector3?)null : ControlIntentPolicy.LookDirection(options.Get("look")), options);
            });
            Bind(module, "request", 1, 2, a => SendIntent(String(a[0]), a.Count == 2 ? Table(a[1]) : new Table(script)));
            Bind(module, "getLocalStatus", 0, 0, a => Row(("assigned", DynValue.NewBoolean(localHasControl)), ("generation", localHasControl ? Id(localControlGeneration) : DynValue.Nil), ("objectId", localHasControl ? Id(localControlledId) : DynValue.Nil)));
            Bind(module, "getLocalState", 0, 0, a => localHasControl ? NetworkWireCodec.Copy(script, localControlState) : DynValue.Nil);
            Bind(module, "getLocalView", 0, 0, a =>
            {
                if (!localHasControl || !TryFind(localControlledId, out var obj)) return DynValue.Nil;
                return Row(("position", Vector(script, obj.transform.position)), ("rotation", Rotation(script, obj.transform.rotation)));
            });
        }

        private static void ValidateHeld(Table options)
        {
            if (!options.Get("aim").IsNil()) Boolean(options.Get("aim"));
            if (!options.Get("use").IsNil()) ValidateIntent("use", Table(options.Get("use")));
        }

        private void ApplyHeld(ControlAssignment assignment, Table options)
        {
            if (!options.Get("aim").IsNil())
            {
                try { ApplyIntent(assignment, "aim", Row(("active", options.Get("aim"))).Table); }
                catch (Exception) { WarnWire("Native held aim rejected."); }
            }
            if (!options.Get("use").IsNil())
            {
                try { ApplyIntent(assignment, "use", Table(options.Get("use"))); }
                catch (Exception) { WarnWire("Native held use rejected."); }
            }
        }

        private DynValue SendIntent(string command, Table options)
        {
            RequireWire(NetworkManager.ServerClientId, "server");
            if (!localHasControl) throw new InvalidOperationException("No assigned avatar.");
            ValidateIntent(command, options);
            if (scheduler.RealTime < nextLocalCommand) return DynValue.Nil;
            nextLocalCommand = scheduler.RealTime + 0.1;
            var data = new Table(script); data.Set("generation", Id(localControlGeneration)); data.Set("options", DynValue.NewTable(options));
            var sequence = checked(++localCommandSequence);
            Send(NetworkManager.ServerClientId, Kind.ControlCommand, sequence, command, DynValue.NewTable(data));
            return Id(sequence);
        }

        private static void ValidateIntent(string command, Table options)
        {
            switch (command)
            {
                case "aim": ControlIntentPolicy.Keys(options, "active"); Boolean(options.Get("active")); break;
                case "use": ControlIntentPolicy.Keys(options, "slot", "action", "active"); ControlIntentPolicy.Index(options.Get("slot")); ControlIntentPolicy.Index(options.Get("action")); Boolean(options.Get("active")); break;
                case "reload": ControlIntentPolicy.Keys(options, "slot", "action"); ControlIntentPolicy.Index(options.Get("slot")); ControlIntentPolicy.Index(options.Get("action")); break;
                case "ability": ControlIntentPolicy.Keys(options, "index", "active"); Gameplay.StageNineValues.Integer(options.Get("index"), 1, 1024); Boolean(options.Get("active")); break;
                case "equip": ControlIntentPolicy.Keys(options, "id", "group", "active"); ControlIntentPolicy.Item(options.Get("id")); ControlIntentPolicy.Index(options.Get("group")); Boolean(options.Get("active")); break;
                case "collect": ControlIntentPolicy.Keys(options, "objectId"); ParseId(options.Get("objectId")); break;
                default: throw new ArgumentException("Unknown gameplay intent.");
            }
        }

        private void ReceiveIntent(ulong sender, Packet packet)
        {
            if (packet.Type == Kind.ControlState)
            {
                if (sender != NetworkManager.ServerClientId || !manager.IsClient || !localHasControl || packet.Name != "" || packet.Id == 0 || packet.Id <= localStateSequence) return;
                var state = Table(packet.Value);
                ControlIntentPolicy.Keys(state, "generation", "inputSequence", "look", "weapons");
                if (ParseId(state.Get("generation")) != localControlGeneration) return;
                localStateSequence = packet.Id; localControlState = NetworkWireCodec.Copy(script, packet.Value);
                return;
            }
            if (packet.Type == Kind.ControlResult)
            {
                if (sender != NetworkManager.ServerClientId || !manager.IsClient || !localHasControl || packet.Id == 0 || packet.Id <= localResultSequence || packet.Id > localCommandSequence) return;
                var result = Table(packet.Value); ControlIntentPolicy.Keys(result, "generation", "accepted");
                if (ParseId(result.Get("generation")) != localControlGeneration) return;
                var accepted = Boolean(result.Get("accepted")); localResultSequence = packet.Id;
                Emit("network.controlResult", Row(("sequence", Id(packet.Id)), ("command", DynValue.NewString(packet.Name)), ("accepted", DynValue.NewBoolean(accepted))));
                return;
            }
            if (!manager.IsServer || !PeerReady(sender) || !controls.TryGetValue(sender, out var assignment) || packet.Id == 0 || packet.Id <= assignment.CommandSequence) return;
            var data = Table(packet.Value); ControlIntentPolicy.Keys(data, "generation", "options");
            if (ParseId(data.Get("generation")) != assignment.Generation) return;
            var options = Table(data.Get("options")); ValidateIntent(packet.Name, options);
            assignment.CommandSequence = packet.Id;
            var acceptedCommand = false;
            var now = scheduler.RealTime;
            if (now >= assignment.NextCommand && now < assignment.Expires && !assignment.StopPending && sceneChange == null && !sceneFault && ValidControl(assignment))
            {
                assignment.NextCommand = now + 0.08;
                try { PollIntentAbilities(assignment); acceptedCommand = ApplyIntent(assignment, packet.Name, options); }
                catch (Exception) { WarnWire("Native gameplay intent rejected."); }
            }
            // Acknowledgement means the native request was accepted, not that an animation or hit completed.
            Send(sender, Kind.ControlResult, packet.Id, packet.Name, Row(("generation", Id(assignment.Generation)), ("accepted", DynValue.NewBoolean(acceptedCommand))));
        }

        private bool ApplyIntent(ControlAssignment assignment, string command, Table options)
        {
            var native = RequireControlledNative(assignment.Object);
            var policy = assignment.Policy;
            switch (command)
            {
                case "aim":
                    if (!policy.Aim) return false;
                    var aim = (native.ItemAbilities ?? Array.Empty<ItemAbility>()).OfType<Aim>().ToArray();
                    return aim.Length == 1 && SetIntentAbility(assignment, native, aim[0], Boolean(options.Get("active")));
                case "use": case "reload":
                    var slot = ControlIntentPolicy.Index(options.Get("slot")); var action = ControlIntentPolicy.Index(options.Get("action"));
                    if (!policy.Combat.Contains((slot, action))) return false;
                    var inventory = CharacterReplicationCommands.Inventory(native);
                    if (slot >= inventory.SlotCount) return false;
                    var active = command == "reload" || Boolean(options.Get("active"));
                    var ability = CharacterReplicationCommands.ResolveCombatAbility(native, slot, action, command == "reload" ? typeof(Reload) : typeof(Use), active);
                    if (command == "use" && active)
                        foreach (var old in assignment.Started.OfType<Use>().Where(x => x != ability).ToArray())
                            if (!SetIntentAbility(assignment, native, old, false)) return false;
                    return SetIntentAbility(assignment, native, ability, active);
                case "ability":
                    var index = Gameplay.StageNineValues.Integer(options.Get("index"), 1, 1024) - 1;
                    if (!policy.Abilities.Contains(index) || index >= (native.Abilities?.Length ?? 0)) return false;
                    var ordinary = native.Abilities[index];
                    if (!assignment.AllowedAbilities.TryGetValue(index, out var permitted) || !ReferenceEquals(permitted, ordinary) || !AllowedOrdinaryAbility(ordinary)) return false;
                    return SetIntentAbility(assignment, native, ordinary, Boolean(options.Get("active")));
                case "equip":
                    var id = ControlIntentPolicy.Item(options.Get("id")); var group = ControlIntentPolicy.Index(options.Get("group"));
                    if (!policy.Equipment.Contains((id, group))) return false;
                    if (!TryGetRecipeSimulation(assignment.Object, out var recipeSimulation))
                    {
                        var item = native.GetComponent<Opsive.UltimateCharacterController.Inventory.ItemSetManager>()?.ItemCollection?.GetItemType(id);
                        if (item == null || CharacterReplicationCommands.Inventory(native).GetItemIdentifierAmount(item) <= 0) return false;
                    }
                    // Never carry a held Use into a different weapon. Stop only abilities this assignment started.
                    ReleaseIntentAbilities(assignment, native);
                    if (assignment.Started.Count != 0) return false;
                    return recipeSimulation != null ? recipeSimulation.Record.Inventory.EquipNetworkItem(id, group, Boolean(options.Get("active")), recipeSimulation.Permit) : CharacterReplicationCommands.Equip(native, id, group, Boolean(options.Get("active")), false);
                case "collect":
                    if (policy.CollectRadius <= 0 || !TryFind(ParseId(options.Get("objectId")), out var pickup) || !pickup.IsNetworkVisibleTo(assignment.Peer) || pickup.gameObject.scene != native.gameObject.scene) return false;
                    if (!CanReachControlLoot(native, pickup, policy.CollectRadius, policy.CollectMask)) return false;
                    return CollectLoot(assignment.Object, pickup, policy.CollectRadius).Number > 0;
                default: return false;
            }
        }

        private readonly RaycastHit[] controlLootHits = new RaycastHit[32];
        private bool CanReachControlLoot(UltimateCharacterLocomotion native, NetworkObject pickup, float radius, int mask)
        {
            if ((native.transform.position - pickup.transform.position).sqrMagnitude > radius * radius) return false;
            var origin = native.transform.position + native.Up * 0.8f;
            var delta = pickup.transform.position - origin;
            if (delta.sqrMagnitude < 0.0025f) return true;
            var count = Physics.RaycastNonAlloc(origin, delta.normalized, controlLootHits, Mathf.Max(0, delta.magnitude - 0.05f), mask, QueryTriggerInteraction.Ignore);
            if (count == controlLootHits.Length) return false;
            for (var i = 0; i < count; i++)
            {
                var hit = controlLootHits[i].transform;
                if (hit != null && !hit.IsChildOf(native.transform) && !hit.IsChildOf(pickup.transform)) return false;
            }
            return true;
        }

        private static bool AllowedOrdinaryAbility(Ability ability) => ability != null && ability.Enabled &&
            !(ability is ItemAbility) && !(ability is Horizen.Characters.Control.ScriptMovementAbility) &&
            !(ability is Opsive.UltimateCharacterController.Character.Abilities.AI.NavMeshAgentMovement) &&
            ability.StartType == Ability.AbilityStartType.Manual && ability.StopType == Ability.AbilityStopType.Manual;

        private bool SetIntentAbility(ControlAssignment assignment, UltimateCharacterLocomotion native, Ability ability, bool active)
        {
            if (ability == null) return false;
            if (!active)
            {
                if (!assignment.Started.Contains(ability)) return false;
                if (ability.IsActive && !native.TryStopAbility(ability, true)) return false;
                assignment.Started.Remove(ability); assignment.HeldUntil.Remove(ability); return true;
            }
            if (!ability.Enabled) return false;
            if (ability.IsActive)
            {
                if (!assignment.Started.Contains(ability)) return false;
                if (assignment.HeldUntil.TryGetValue(ability, out var deadline) && scheduler.RealTime >= deadline) return false;
                if (!(ability is Reload)) assignment.HeldUntil[ability] = scheduler.RealTime + 0.35;
                return true;
            }
            if (assignment.Started.Count >= 32) return false;
            var started = ability is ItemAbility item ? native.TryStartAbility(item, false) : native.TryStartAbility(ability);
            if (started)
            {
                assignment.Started.Add(ability);
                if (!(ability is Reload)) assignment.HeldUntil[ability] = scheduler.RealTime + 0.35;
            }
            return started;
        }

        private void ReleaseIntentAbilities(ControlAssignment assignment, UltimateCharacterLocomotion native)
        {
            foreach (var ability in assignment.Started.ToArray())
            {
                try { if (ability.IsActive && !native.TryStopAbility(ability, true)) { WarnWire("Controlled ability refused to stop."); continue; } assignment.Started.Remove(ability); assignment.HeldUntil.Remove(ability); }
                catch (Exception) { WarnWire("Controlled ability cleanup failed."); }
            }
        }
        private void PollIntentAbilities(ControlAssignment assignment)
        {
            var native = RequireControlledNative(assignment.Object);
            foreach (var ability in assignment.Started.ToArray())
            {
                if (!ability.IsActive) { assignment.Started.Remove(ability); assignment.HeldUntil.Remove(ability); continue; }
                if (assignment.Expires <= 0 || assignment.HeldUntil.TryGetValue(ability, out var until) && scheduler.RealTime >= until)
                {
                    try { SetIntentAbility(assignment, native, ability, false); }
                    catch (Exception) { WarnWire("Controlled ability lease cleanup failed."); }
                }
            }
        }

        /// <summary>Send a bounded private HUD view only to the current assigned peer.</summary>
        private void SendControlState(ControlAssignment assignment)
        {
            if (scheduler.RealTime < assignment.NextState) return;
            assignment.NextState = scheduler.RealTime + 0.2;
            var native = RequireControlledNative(assignment.Object);
            var inventory = native.GetComponent<Opsive.UltimateCharacterController.Inventory.InventoryBase>();
            var rows = new Table(script); var index = 0;
            foreach (var pair in assignment.Policy.Combat.OrderBy(x => x.Slot).ThenBy(x => x.Action))
            {
                if (index >= 8) break;
                if (inventory == null || pair.Slot >= inventory.SlotCount || !(inventory.GetActiveCharacterItem(pair.Slot)?.GetItemAction(pair.Action) is ShootableAction weapon) || weapon.MainClipModule == null || weapon.MainAmmoModule == null) continue;
                rows.Set(++index, Row(("slot", DynValue.NewNumber(pair.Slot)), ("action", DynValue.NewNumber(pair.Action)), ("clip", DynValue.NewNumber(weapon.ClipRemainingCount)), ("capacity", DynValue.NewNumber(weapon.ClipSize)), ("reserve", DynValue.NewNumber(weapon.AmmoRemainingCount)), ("reloading", DynValue.NewBoolean(weapon.MainReloaderModule != null && weapon.IsReloading()))));
            }
            var look = assignment.LookActive ? assignment.LookDirection : native.transform.forward;
            Send(assignment.Peer, Kind.ControlState, checked(++assignment.StateSequence), "", Row(("generation", Id(assignment.Generation)), ("inputSequence", Id(assignment.AcceptedSequence)), ("look", Vector(script, look)), ("weapons", DynValue.NewTable(rows))));
        }

    }
}
