using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Networking.Characters;
using MoonSharp.Interpreter;
using Unity.Netcode;
using UnityEngine;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Character.Abilities;
using Opsive.UltimateCharacterController.Traits;
using static Horizen.Entities.LuaValues;
using Kind = Horizen.Networking.Scripting.NetworkWireCodec.Kind;
using Packet = Horizen.Networking.Scripting.NetworkWireCodec.Packet;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        private readonly Dictionary<ulong, ControlAssignment> controls = new Dictionary<ulong, ControlAssignment>();
        private readonly Dictionary<NetworkObject, ControlAssignment> controlQuarantine = new Dictionary<NetworkObject, ControlAssignment>();
        private ulong controlGeneration;
        private ulong localControlGeneration, localControlledId;
        private ulong localInputSequence;
        private double nextLocalInput;
        private bool localHasControl;

        /// <summary>Explicit server assignments decouple player intent from native UCC network ownership.</summary>
        private void RegisterControl(Table network)
        {
            var module = new Table(script);
            network.Set("Control", DynValue.NewTable(module));
            Bind(module, "assign", 2, 3, a => AssignControl(ParseId(a[0]), Resolve(a[1]), ControlIntentPolicy.Parse(a.Count == 3 ? Table(a[2]) : new Table(script))));
            RegisterIntents(module);
            RegisterControlCamera(module);
            RegisterResponsiveness(module);
            RegisterReconnect(module);
            Bind(module, "revoke", 1, 1, a => { Server(); var peer = ParseId(a[0]); CancelReconnect(peer, true); return DynValue.NewBoolean(RevokeControl(peer, true)); });
            Bind(module, "get", 1, 1, a => { Server(); return controls.TryGetValue(ParseId(a[0]), out var assigned) && ValidControl(assigned) ? Wrap(assigned.Object) : DynValue.Nil; });
            Bind(module, "getLocal", 0, 0, a => localHasControl && TryFind(localControlledId, out var obj) ? Wrap(obj) : DynValue.Nil);
            Bind(module, "move", 2, 2, a => SendControl(Input(a[0]), Input(a[1])));
        }

        private bool ValidControl(ControlAssignment assignment)
        {
            var obj = assignment.Object;
            if (obj == null || !TryFind(obj.NetworkObjectId, out var current) || current != obj || !CanWriteControlled(obj) || obj.IsPlayerObject || !obj.IsNetworkVisibleTo(assignment.Peer)) return false;
            var native = RequireControlledNative(obj, false);
            if (native == null || !native.Alive || !native.isActiveAndEnabled || native.LookSource == null || native.GetComponent<UltimateCharacterLocomotionHandler>() != null) return false;
            var movement = native.GetAbility<Horizen.Characters.Control.ScriptMovementAbility>();
            var health = native.GetComponent<Health>();
            if (assignment.Policy.RequireIdentity && !HasAdmissionIdentity(assignment.Peer)) return false;
            if (assignment.Policy.Look && (!(native.LookSource is LocalLookSource look) || look != assignment.LookSource || !look.isActiveAndEnabled)) return false;
            return movement != null && movement.Enabled && movement.StartType == Opsive.UltimateCharacterController.Character.Abilities.Ability.AbilityStartType.Manual && movement.StopType == Opsive.UltimateCharacterController.Character.Abilities.Ability.AbilityStopType.Manual && (health == null || health.IsAlive());
        }

        private DynValue AssignControl(ulong peer, NetworkObject obj, ControlIntentPolicy policy)
        {
            Server(); RequireVariableSession(); RequireClient(peer);
            if (!PeerReady(peer) || controls.Count + controlQuarantine.Count >= 256 || controlQuarantine.ContainsKey(obj) || controls.ContainsKey(peer) || controls.Values.Any(x => x.Object == obj)) throw new InvalidOperationException("Client must be ready and both client and avatar unassigned.");
            if (sceneChange != null || sceneFault) throw new InvalidOperationException("Cannot assign control during scene synchronization.");
            CheckRecipeReservation(peer, obj);
            if (TryGetRecipeSimulation(obj, out var simulation) && simulation.ContentOperation != null && !simulation.ContentOperation.IsDone)
                throw new InvalidOperationException("Wait for recipe content construction before assigning control.");
            var assignment = new ControlAssignment(peer, obj, checked(++controlGeneration), policy);
            assignment.LookSource = CanWriteControlled(obj) ? RequireControlledNative(obj, false).LookSource as LocalLookSource : null;
            if (!ValidControl(assignment)) throw new InvalidOperationException("Control requires a visible, ready, server-owned AI/Lua UCC character with a native look source and authored script movement ability.");
            // Stage 17 graph authority checks revoke existing AI before manual input is accepted.
            var native = RequireControlledNative(obj);
            foreach (var index in policy.Abilities)
            {
                if (index >= (native.Abilities?.Length ?? 0) || !AllowedOrdinaryAbility(native.Abilities[index])) throw new ArgumentException("Invalid manual ordinary ability permission.");
                assignment.AllowedAbilities.Add(index, native.Abilities[index]);
            }
            BeforeControlAssigned?.Invoke(native.gameObject);
            if (native.ActiveItemAbilityCount != 0)
                throw new InvalidOperationException("Stop existing item abilities before granting gameplay control.");
            if (policy.Look)
            {
                assignment.PreviousLookTarget = assignment.LookSource.Target;
                assignment.LookTarget = new GameObject("Horizen Controlled Look Target") { hideFlags = HideFlags.DontSave };
                assignment.LookTarget.transform.SetParent(native.transform, false);
                assignment.LookDirection = native.transform.forward;
            }
            controls.Add(peer, assignment);
            try
            {
                CharacterReplicationCommands.Stop(native);
                Send(peer, Kind.ControlGrant, assignment.Generation, "", Id(obj.NetworkObjectId));
            }
            catch { controls.Remove(peer); if (!StopControl(assignment)) controlQuarantine[obj] = assignment; DestroyControlLook(assignment); throw; }
            Emit("network.controlAssigned", Row(("client", Id(peer)), ("character", Wrap(obj))));
            return DynValue.True;
        }

        private bool RevokeControl(ulong peer, bool notify)
        {
            if (!controls.TryGetValue(peer, out var assignment)) return false;
            controls.Remove(peer);
            if (!StopControl(assignment) && assignment.Object != null) controlQuarantine[assignment.Object] = assignment;
            DestroyControlLook(assignment);
            if (notify && PeerReady(peer))
            {
                try { Send(peer, Kind.ControlGrant, assignment.Generation, "", DynValue.Nil); }
                catch (Exception) { WarnWire("Control revocation notification failed."); }
            }
            Emit("network.controlRevoked", Id(peer));
            return true;
        }

        private bool StopControl(ControlAssignment assignment)
        {
            assignment.Moving = false;
            assignment.Expires = 0;
            assignment.StopPending = true;
            RestoreControlLook(assignment);
            try
            {
                // Local authority may still exist after the character dies or becomes invisible.
                if (assignment.Object != null && CanWriteControlled(assignment.Object))
                {
                    var native = RequireControlledNative(assignment.Object, false);
                    try { ReleaseIntentAbilities(assignment, native); }
                    finally { CharacterReplicationCommands.Stop(native); }
                    if (assignment.Started.Any(ability => ability.IsActive)) return false;
                }
                assignment.StopPending = false;
                return true;
            }
            catch (Exception) { WarnWire("Native controlled avatar did not stop cleanly."); return false; }
        }

        private static void RestoreControlLook(ControlAssignment assignment)
        {
            if (assignment.LookSource != null && assignment.LookTarget != null && assignment.LookSource.Target == assignment.LookTarget.transform)
                assignment.LookSource.Target = assignment.PreviousLookTarget;
            assignment.LookActive = false;
        }

        private static void DestroyControlLook(ControlAssignment assignment)
        {
            RestoreControlLook(assignment);
            if (assignment.LookTarget != null) UnityEngine.Object.Destroy(assignment.LookTarget);
            assignment.LookTarget = null;
        }

        private static void UpdateControlLook(ControlAssignment assignment)
        {
            if (!assignment.LookActive || assignment.LookTarget == null || assignment.LookSource == null) return;
            assignment.LookTarget.transform.position = assignment.LookSource.LookPosition(false) + assignment.LookDirection * 100;
            assignment.LookSource.Target = assignment.LookTarget.transform;
        }

        private DynValue SendControl(float horizontal, float forward, Vector3? look = null, Table held = null)
        {
            RequireWire(NetworkManager.ServerClientId, "server");
            if (!localHasControl) throw new InvalidOperationException("No assigned controlled avatar.");
            if (scheduler.RealTime < nextLocalInput) return DynValue.False;
            nextLocalInput = scheduler.RealTime + 0.05;
            var data = new Table(script);
            data.Set("generation", Id(localControlGeneration));
            data.Set("horizontal", DynValue.NewNumber(horizontal));
            data.Set("forward", DynValue.NewNumber(forward));
            if (look.HasValue) data.Set("look", Vector(script, look.Value));
            if (held != null) foreach (var name in new[] { "aim", "use" }) if (!held.Get(name).IsNil()) data.Set(name, held.Get(name));
            var sequence = checked(++localInputSequence);
            SendTransient(NetworkManager.ServerClientId, Kind.ControlInput, sequence, "", DynValue.NewTable(data));
            if (predictionEnabled && !manager.IsServer) prediction.Record(sequence, new Vector2(horizontal, forward), look, scheduler.RealTime);
            return DynValue.True;
        }

        private void ReceiveControl(ulong sender, Packet packet)
        {
            if (packet.Name != "" || packet.Id == 0) return;
            if (packet.Type == Kind.ControlGrant)
            {
                if (sender != NetworkManager.ServerClientId || manager.IsServer && !manager.IsHost || !manager.IsClient) return;
                if (packet.Id < localControlGeneration || packet.Id == localControlGeneration && (!localHasControl || !packet.Value.IsNil())) return;
                var id = packet.Value.IsNil() ? 0 : ParseId(packet.Value);
                localControlGeneration = packet.Id;
                localHasControl = !packet.Value.IsNil();
                controlCamera = null;
                ResetPrediction();
                localControlledId = id;
                localInputSequence = localCommandSequence = localResultSequence = localStateSequence = 0;
                localControlState = DynValue.Nil;
                nextLocalInput = nextLocalCommand = 0;
                Emit("network.localControlChanged", localHasControl ? Id(localControlledId) : DynValue.Nil);
                return;
            }
            if (!manager.IsServer || !PeerReady(sender) || !controls.TryGetValue(sender, out var assignment) || packet.Id <= assignment.Sequence || sceneChange != null || sceneFault || !ValidControl(assignment)) return;
            var data = Table(packet.Value);
            ControlIntentPolicy.Keys(data, "generation", "horizontal", "forward", "look", "aim", "use");
            ValidateHeld(data);
            if (ParseId(data.Get("generation")) != assignment.Generation) return;
            var horizontal = Input(data.Get("horizontal"));
            var forward = Input(data.Get("forward"));
            var look = data.Get("look").IsNil() ? (Vector3?)null : ControlIntentPolicy.LookDirection(data.Get("look"));
            if (look.HasValue && !assignment.Policy.Look) return;
            var now = scheduler.RealTime;
            assignment.Sequence = packet.Id;
            if (now < assignment.NextInput) return;
            if ((assignment.StopPending || assignment.Expires > 0 && now >= assignment.Expires) && !StopControl(assignment)) return;
            if (assignment.Expires == 0 && assignment.Started.Any(ability => ability.IsActive)) return;
            assignment.NextInput = now + 0.04;
            assignment.Expires = now + 0.35;
            var native = RequireControlledNative(assignment.Object);
            var movement = native.GetAbility<Horizen.Characters.Control.ScriptMovementAbility>();
            if (look.HasValue)
            {
                // Direction only: never trust a client-provided ray origin or hit target.
                var up = native.Up;
                var desired = look.Value;
                var planar = Vector3.ProjectOnPlane(desired, up);
                if (planar.sqrMagnitude < 0.0001f) planar = Vector3.ProjectOnPlane(native.transform.forward, up);
                var pitch = Mathf.Clamp(Vector3.Dot(desired, up), -0.996f, 0.996f);
                desired = planar.normalized * Mathf.Sqrt(1 - pitch * pitch) + up * pitch;
                var elapsed = Mathf.Clamp((float)(now - assignment.LastLook), 0.04f, 0.1f);
                assignment.LookDirection = Vector3.RotateTowards(assignment.LookDirection, desired, 360 * Mathf.Deg2Rad * elapsed, 0).normalized;
                assignment.LastLook = now;
                assignment.LookActive = true;
                UpdateControlLook(assignment);
                movement.Facing = Vector3.ProjectOnPlane(assignment.LookDirection, up);
                movement.TurnRate = 360;
            }
            else
            {
                RestoreControlLook(assignment);
                movement.Facing = null;
            }
            // Zero movement remains a heartbeat and must not cancel a held item ability.
            if (horizontal == 0 && forward == 0 && !assignment.LookActive)
            {
                CharacterReplicationCommands.Stop(native); assignment.Moving = false;
            }
            else assignment.Moving = CharacterReplicationCommands.Move(native, new Vector2(horizontal, forward), false);
            PollIntentAbilities(assignment);
            ApplyHeld(assignment, data);
            assignment.AcceptedSequence = packet.Id;
        }

        private void PollControl()
        {
            PollPrediction();
            PollLocalControlCamera();
            if (manager == null || !manager.IsServer) return;
            foreach (var entry in controlQuarantine.ToArray())
                if (entry.Key == null || StopControl(entry.Value)) controlQuarantine.Remove(entry.Key);
            foreach (var assignment in controls.Values.ToArray())
            {
                try
                {
                    if (!PeerReady(assignment.Peer) || !ValidControl(assignment) || sceneChange != null || sceneFault) { RevokeControl(assignment.Peer, true); continue; }
                    if (assignment.StopPending || assignment.Expires > 0 && scheduler.RealTime >= assignment.Expires) StopControl(assignment);
                    else if (assignment.Expires > 0) UpdateControlLook(assignment);
                    PollIntentAbilities(assignment);
                    SendControlState(assignment);
                    SendControlPose(assignment);
                }
                catch (Exception) { WarnWire("Controlled avatar state update failed; possession revoked."); RevokeControl(assignment.Peer, true); }
            }
        }

        private void StopControls()
        {
            var failures = new List<Exception>();
            foreach (var assignment in controls.Values.Concat(controlQuarantine.Values).ToArray())
                try { try { StopControl(assignment); } finally { DestroyControlLook(assignment); } }
                catch (Exception exception) { failures.Add(exception); }
            controls.Clear(); controlQuarantine.Clear();
            localHasControl = false;
            ResetPrediction(); predictionEnabled = false; predictionVisual = false;
            ClearHistory(); historyEnabled = false; reconnectPending.Clear();
            controlCamera = null;
            localControlledId = localControlGeneration = localInputSequence = controlGeneration = 0;
            localCommandSequence = localResultSequence = localStateSequence = 0;
            localControlState = DynValue.Nil;
            nextLocalInput = nextLocalCommand = 0;
            if (failures.Count != 0) throw new AggregateException("Network control cleanup failed.", failures);
        }

        private sealed class ControlAssignment
        {
            internal readonly ulong Peer, Generation;
            internal readonly NetworkObject Object;
            internal readonly ControlIntentPolicy Policy;
            internal readonly HashSet<Ability> Started = new HashSet<Ability>();
            internal readonly Dictionary<int, Ability> AllowedAbilities = new Dictionary<int, Ability>();
            internal readonly Dictionary<Ability, double> HeldUntil = new Dictionary<Ability, double>();
            internal ulong Sequence, AcceptedSequence, CommandSequence, StateSequence, PoseSequence;
            internal double NextPose;
            internal double NextState;
            internal LocalLookSource LookSource;
            internal Transform PreviousLookTarget;
            internal GameObject LookTarget;
            internal Vector3 LookDirection;
            internal bool LookActive;
            internal double NextCommand, LastLook;
            internal bool Moving, StopPending;
            internal double NextInput, Expires;
            internal ControlAssignment(ulong peer, NetworkObject obj, ulong generation, ControlIntentPolicy policy) { Peer = peer; Object = obj; Generation = generation; Policy = policy; }
        }
    }
}
