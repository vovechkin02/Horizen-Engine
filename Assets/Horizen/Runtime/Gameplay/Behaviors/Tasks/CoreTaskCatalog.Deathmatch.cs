using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Networking;
using Horizen.Networking.Characters;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Character.Abilities;
using Opsive.UltimateCharacterController.Character.Abilities.Items;
using Opsive.UltimateCharacterController.Inventory;
using Opsive.UltimateCharacterController.Items.Actions;
using Opsive.UltimateCharacterController.Traits;
using UnityEngine;
using Status = Unity.Behavior.Node.Status;

namespace Horizen.Gameplay.Behaviors.Tasks
{
    internal static partial class CoreTaskCatalog
    {
        private const string Dm = "Deathmatch/";
        private static readonly (string, Type) SubjectArgument = ("subject", typeof(GameObject));
        private static readonly (string, Type) DistanceArgument = ("distance", typeof(float));
        private static readonly (string, Type) ThresholdArgument = ("threshold", typeof(float));
        private static readonly (string, Type) AngleArgument = ("angle", typeof(float));
        private static readonly (string, Type) OffsetArgument = ("offset", typeof(Vector3));
        private static readonly (string, Type) DurationArgument = ("duration", typeof(float));

        /// <summary>Deathmatch-specific native task adapters; policy and candidate sets are supplied by Lua.</summary>
        private static void RegisterDeathmatch()
        {
            Add(Dm + "Conditions/Attack/IsTargetInSight", null, n => Test(TacticalPerception.Visible(n.Actor, n.Arg<GameObject>(0), n.Arg<float>(1), n.Arg<float>(2), n.Arg<int>(3), n.Arg<Vector3>(4))), SubjectArgument, DistanceArgument, AngleArgument, MaskArgument, OffsetArgument);
            Add(Dm + "Conditions/Attack/IsTargetWithinDistance", null, n => Test(Near(n.Actor, n.Arg<GameObject>(0), n.Arg<float>(1))), SubjectArgument, DistanceArgument);
            Add(Dm + "Conditions/Attack/IsHealthLow", null, n => Test(HealthFraction(NativeSelf(n)) <= Mathf.Clamp01(n.Arg<float>(0))), ThresholdArgument);
            Add(Dm + "Conditions/Attack/IsAmmoLow", null, n =>
            {
                var weapon = Weapon(n, 0, 1);
                return Test(weapon != null && (long)weapon.ClipRemainingCount + weapon.AmmoRemainingCount <= n.Arg<int>(2));
            }, SlotArgument, ActionArgument, ("amount", typeof(int)));
            Add(Dm + "Conditions/Attack/ShouldFlee", null, n => Test(HealthFraction(NativeSelf(n)) <= Mathf.Clamp01(n.Arg<float>(0)) || (Weapon(n, 1, 2) is ShootableAction weapon && weapon.ClipRemainingCount + (long)weapon.AmmoRemainingCount == 0)), ThresholdArgument, SlotArgument, ActionArgument);
            foreach (var task in new[] { "IsNearAmmo", "IsNearGrenade", "IsNearPowerAmmo", "IsTargetNearExplosive" })
            {
                Add(Dm + "Conditions/Attack/" + task, typeof(GameObject), n =>
                {
                    var subject = n.Arg<GameObject>(0);
                    if (!TacticalPerception.Living(subject)) return Status.Failure;
                    return Found(n, TacticalPerception.Nearest(subject, n.Arg<List<GameObject>>(1), candidate => Near(subject, candidate, n.Arg<float>(2))));
                }, SubjectArgument, CandidatesArgument, DistanceArgument);
            }
            Add(Dm + "Actions/Attack/Attack", null, Attack, SubjectArgument, SlotArgument, ActionArgument, DistanceArgument, AngleArgument, MaskArgument, OffsetArgument, DurationArgument);
            Add(Dm + "Actions/Attack/DetermineWeapon", typeof(int), n =>
            {
                var inventory = CharacterReplicationCommands.Inventory(NativeSelf(n));
                var best = -1; long ammo = 0;
                for (var slot = 0; slot < inventory.SlotCount; slot++)
                {
                    var weapon = inventory.GetActiveCharacterItem(slot)?.GetItemAction(n.Arg<int>(0)) as ShootableAction;
                    if (weapon?.MainClipModule == null || weapon.MainAmmoModule == null) continue;
                    var quantity = (long)weapon.ClipRemainingCount + weapon.AmmoRemainingCount;
                    if (quantity <= ammo) continue;
                    best = slot; ammo = quantity;
                }
                return best < 0 ? Status.Failure : n.Store(best);
            }, ActionArgument);
            Add(Dm + "Actions/Attack/AttackMovement", null, n =>
            {
                var subject = n.Arg<GameObject>(0);
                if (!TacticalPerception.Living(subject)) return Status.Failure;
                var origin = n.Actor.transform.position;
                var delta = origin - subject.transform.position;
                var range = Positive(n.Arg<float>(3));
                if (Mathf.Abs(delta.magnitude - range) <= n.Arg<float>(2)) return Status.Success;
                var goal = subject.transform.position + (delta.sqrMagnitude < 0.001f ? -n.Actor.transform.forward : delta.normalized) * range;
                return Navigate(n, goal, 1, 2);
            }, SubjectArgument, SpeedArgument, ArrivalArgument, ("range", typeof(float)));
            foreach (var task in new[] { "SearchForAmmo", "SearchForHealth" })
            {
                Add(Dm + "Actions/Attack/" + task, typeof(GameObject), n =>
                {
                    var candidates = n.Arg<List<GameObject>>(0);
                    if (candidates.Count == 0) candidates = n.Relay.Tactics.Resources(task == "SearchForAmmo" ? "ammo" : "health");
                    var best = TacticalPerception.Nearest(n.Actor, candidates, candidate => true);
                    if (best == null) return Status.Failure;
                    var status = Navigate(n, best.transform.position, 1, 2);
                    return status == Status.Success ? n.Store(best) : status;
                }, CandidatesArgument, SpeedArgument, ArrivalArgument);
            }
            Alias(Dm + "Actions/Attack/SearchForTarget", MovementPrefix + "Search");
            Alias(Dm + "Actions/Attack/Flee", MovementPrefix + "Flee");
            Alias(Dm + "Actions/Attack/EvadeGrenade", MovementPrefix + "Evade");
            Add(Dm + "Actions/Attack/CheckForUpdatedTarget", typeof(GameObject), n => Found(n, See(n, 0, 1, 2, 3, 4)), CandidatesArgument, DistanceArgument, AngleArgument, MaskArgument, OffsetArgument);
            Add(Dm + "Actions/Attack/CheckForTargetSwitch", typeof(GameObject), n =>
            {
                var best = See(n, 0, 1, 2, 3, 4);
                var current = n.Arg<GameObject>(5);
                if (best == null && TacticalPerception.Visible(n.Actor, current, n.Arg<float>(1), n.Arg<float>(2), n.Arg<int>(3), n.Arg<Vector3>(4))) best = current;
                return Found(n, best);
            }, CandidatesArgument, DistanceArgument, AngleArgument, MaskArgument, OffsetArgument, ("current", typeof(GameObject)));
            Add(Dm + "Actions/Attack/SpeedChangeMovement", null, n =>
            {
                return Test(SetSelfAbility(n, "SpeedChange", n.Arg<bool>(0)));
            }, StartArgument);
            // Uses the authored item action; no synthesized projectile, damage or inventory state.
            Add(Dm + "Actions/Attack/TryThrowGrenade", null, n =>
            {
                var inventory = CharacterReplicationCommands.Inventory(NativeSelf(n, true));
                var slot = n.Arg<int>(1);
                if (slot < 0 || slot >= inventory.SlotCount || !(inventory.GetActiveCharacterItem(slot)?.GetItemAction(n.Arg<int>(2)) is ThrowableAction)) return Status.Failure;
                return Attack(n);
            }, SubjectArgument, SlotArgument, ActionArgument, DistanceArgument, AngleArgument, MaskArgument, OffsetArgument, DurationArgument);
            Add(Dm + "Actions/Cover/FindCover", typeof(Vector3), n =>
            {
                var point = TacticalPerception.Cover(n.Actor, n.Arg<GameObject>(0), n.Arg<List<GameObject>>(1), n.Arg<int>(2), n.Relay.CanReserveCover);
                return point != null && n.Relay.ReserveCover(point) ? n.Store(point.transform.position) : Status.Failure;
            }, ("threat", typeof(GameObject)), ("points", typeof(List<GameObject>)), MaskArgument);
            Alias(Dm + "Actions/Cover/CoverMovement", MovementPrefix + "Cover");
            Add(Dm + "Actions/Cover/ReleaseCover", null, n => Done(() => { n.Relay.ReleaseCover(); n.Relay.Tactics.ReleaseCover(n.Actor); }));
            Add(Dm + "Actions/Cover/StartCover", null, n =>
            {
                return Test(SetSelfAbility(n, n.Arg<string>(0), true));
            }, AbilityArgument);
            Add(Dm + "Actions/Team/FindLeader", typeof(GameObject), n =>
            {
                var candidates = n.Arg<List<GameObject>>(0);
                if (candidates.Count == 0) candidates = n.Relay.Tactics.Teammates(n.Actor);
                return Found(n, TacticalPerception.Nearest(n.Actor, candidates, actor => actor.GetComponent<BehaviorSignalRelay>()?.Live == true && (!n.Relay.Tactics.HasMember(n.Actor) || n.Relay.Tactics.SameTeam(n.Actor, actor))));
            }, CandidatesArgument);
            Add(Dm + "Actions/Team/VFormation", null, n =>
            {
                var leader = n.Arg<GameObject>(0); var index = n.Arg<int>(3); var spacing = n.Arg<float>(4);
                if (!TacticalPerception.Living(leader) || leader == n.Actor || index < 0 || index > 128 || spacing <= 0) return Status.Failure;
                if (index == 0)
                {
                    if (n.Subject != leader)
                    {
                        n.Cleanup?.Invoke(); n.Subject = leader;
                        var actor = n.Actor; var match = n.Relay.Tactics;
                        n.Cleanup = () => match.LeaveQueue(actor, leader, "vFormation");
                    }
                    index = n.Relay.Tactics.JoinQueue(n.Actor, leader, "vFormation");
                    if (index < 1) return Status.Failure;
                }
                else if (n.Cleanup != null) { n.Cleanup(); n.Cleanup = null; n.Subject = null; }
                var row = (index + 1) / 2;
                var side = index % 2 == 0 ? 1 : -1;
                var goal = leader.transform.position - leader.transform.forward * row * spacing + leader.transform.right * row * side * spacing;
                return Maintain(n, goal, 1, 2);
            }, ("leader", typeof(GameObject)), SpeedArgument, ArrivalArgument, ("index", typeof(int)), ("spacing", typeof(float)));
            foreach (var task in new[] { "RequestBackup", "UpdateBackupRequest" })
            {
                Add(Dm + "Actions/Team/" + task, null, n =>
                {
                    var sent = false;
                    var teammates = n.Arg<List<GameObject>>(0);
                    if (teammates != null && teammates.Count == 0) teammates = n.Relay.Tactics.Teammates(n.Actor);
                    if (teammates == null || teammates.Count > 128) return Status.Failure;
                    foreach (var teammate in teammates.Distinct())
                    {
                        if (teammate == n.Actor || !TacticalPerception.Living(teammate) || n.Relay.Tactics.HasMember(n.Actor) && !n.Relay.Tactics.SameTeam(n.Actor, teammate)) continue;
                        sent |= teammate.GetComponent<BehaviorSignalRelay>()?.Send("deathmatch.backup", n.Arg<string>(1)) == true;
                    }
                    return Test(sent);
                }, ("teammates", typeof(List<GameObject>)), ("payload", typeof(string)));
            }
            Add(Dm + "Conditions/Team/ShouldProvideBackup", typeof(string), n => n.Relay.Receive("deathmatch.backup", out var payload) ? n.Store(payload) : Status.Failure);
            Add(Dm + "Conditions/Team/ShouldLeadSearch", null, n => Test(n.Arg<GameObject>(0) == n.Actor), ("leader", typeof(GameObject)));
            Add(Dm + "Actions/Utility/AddTargetToGameObjectSet", typeof(List<GameObject>), n =>
            {
                var list = n.Arg<List<GameObject>>(0);
                var subject = n.Arg<GameObject>(1);
                if (list == null || subject == null || list.Count >= 128 && !list.Contains(subject)) return Status.Failure;
                var result = list.Where(actor => actor != null).Distinct().ToList();
                if (!result.Contains(subject)) result.Add(subject);
                return n.Store(result);
            }, ("objects", typeof(List<GameObject>)), SubjectArgument);
            Add(Dm + "Actions/Utility/GetLastPosition", typeof(Vector3), n =>
            {
                var subject = n.Arg<GameObject>(0);
                return n.Store(subject != null ? subject.transform.position : n.Arg<Vector3>(1));
            }, SubjectArgument, ("previous", typeof(Vector3)));
            Add(Dm + "Actions/Utility/Reset", null, n =>
            {
                var native = NativeSelf(n, true);
                if (n.Relay.Motion != null || n.Relay.CombatOwner != null) return Status.Failure;
                n.Relay.ReleaseCover();
                n.Relay.Tactics.ReleaseCover(n.Actor);
                var source = native.GetComponent<LocalLookSource>();
                if (source != null) source.Target = null;
                return Status.Success;
            });
        }

        private static void Alias(string name, string original) => Entries.Add(name, Get(original));

        private static bool Near(GameObject origin, GameObject target, float range) => TacticalPerception.Living(target) && origin != null && target != origin && range >= 0 && Vector3.Distance(origin.transform.position, target.transform.position) <= range;
        private static float HealthFraction(UltimateCharacterLocomotion native)
        {
            var health = CharacterReplicationCommands.Health(native);
            var max = health.HealthAttribute?.MaxValue ?? 0;
            return max > 0 ? Mathf.Clamp01(health.HealthValue / max) : 0;
        }
        private static ShootableAction Weapon(CoreTaskNode n, int slot, int action)
        {
            var inventory = CharacterReplicationCommands.Inventory(NativeSelf(n));
            var index = n.Arg<int>(slot);
            if (index < 0 || index >= inventory.SlotCount) return null;
            var weapon = inventory.GetActiveCharacterItem(index)?.GetItemAction(n.Arg<int>(action)) as ShootableAction;
            return weapon?.MainClipModule != null && weapon.MainAmmoModule != null ? weapon : null;
        }

        private static Status Attack(CoreTaskNode n)
        {
            var native = NativeSelf(n, true);
            var target = n.Arg<GameObject>(0);
            if (n.Relay.Tactics.SameTeam(n.Actor, target) || !TacticalPerception.Visible(n.Actor, target, n.Arg<float>(3), n.Arg<float>(4), n.Arg<int>(5), n.Arg<Vector3>(6))) return Status.Failure;
            if (n.Arg<float>(7) <= 0 || n.Arg<float>(7) > 60) return Status.Failure;
            if (n.Cleanup != null && n.Subject != target) return Status.Failure;
            if (n.Cleanup == null)
            {
                n.Subject = target;
                var source = native.GetComponent<LocalLookSource>();
                if (source == null || n.Relay.CombatOwner != null) return Status.Failure;
                var inventory = CharacterReplicationCommands.Inventory(native);
                var slot = n.Arg<int>(1); var action = n.Arg<int>(2);
                if (slot < 0 || slot >= inventory.SlotCount || inventory.GetActiveCharacterItem(slot)?.GetItemAction(action) == null) return Status.Failure;
                var ability = (native.ItemAbilities ?? Array.Empty<ItemAbility>()).OfType<Use>().Where(a => a.ActionID == action && (a.SlotID == slot || a.SlotID == -1)).OrderByDescending(a => a.SlotID == slot).FirstOrDefault();
                if (ability == null || ability.IsActive) return Status.Failure;
                var previous = source.Target;
                var aimedAt = target.transform;
                source.Target = aimedAt;
                n.Relay.CombatOwner = n;
                n.Cleanup = () =>
                {
                    try
                    {
                        if (native != null && n.Relay != null && n.Relay.CanCleanUp && ability.IsActive) native.TryStopAbility(ability, true);
                        if (source != null && n.Relay != null && n.Relay.CanCleanUp && source.Target == aimedAt) source.Target = previous;
                    }
                    finally { if (n.Relay != null && n.Relay.CombatOwner == n) n.Relay.CombatOwner = null; }
                };
                if (!CharacterReplicationCommands.Combat<Use>(native, slot, action, true)) return Status.Failure;
                n.Deadline = Time.time + n.Arg<float>(7);
                return Status.Running;
            }
            return Time.time >= n.Deadline ? Status.Success : Status.Running;
        }
    }
}
