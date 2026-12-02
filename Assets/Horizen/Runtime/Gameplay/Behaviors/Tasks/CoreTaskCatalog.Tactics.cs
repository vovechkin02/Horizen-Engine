using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Gameplay.Behaviors.Tactics;
using Horizen.Networking.Characters;
using Opsive.UltimateCharacterController.Character.Abilities.Items;
using Opsive.UltimateCharacterController.Inventory;
using Opsive.UltimateCharacterController.Items;
using Opsive.UltimateCharacterController.Items.Actions;
using Opsive.UltimateCharacterController.Items.Actions.Modules.Shootable;
using Horizen.Characters.Inventory;
using UnityEngine;
using Status = Unity.Behavior.Node.Status;

namespace Horizen.Gameplay.Behaviors.Tasks
{
    internal static partial class CoreTaskCatalog
    {
        /// <summary>Registers extended native tactical tasks without changing the existing Stage 16 schemas.</summary>
        private static void RegisterTactics()
        {
            Add("Movement/DiscoverTargets", typeof(List<GameObject>), n => n.Store(n.Relay.Tactics.Discover(n.Actor, n.Arg<int>(0), n.Arg<string>(1), n.Arg<bool>(2))), ("layers", typeof(int)), ("tag", typeof(string)), ("enemiesOnly", typeof(bool)));
            Add("Movement/AdvancedSight", typeof(GameObject), n =>
            {
                var candidates = n.Arg<List<GameObject>>(0);
                if (candidates.Count == 0) candidates = n.Relay.Tactics.Discover(n.Actor, n.Arg<int>(1), n.Arg<string>(2), true);
                var target = TacticalPerception.Nearest(n.Actor, candidates, other => TacticalMatch.Matches(other, n.Arg<int>(1), n.Arg<string>(2)) && !n.Relay.Tactics.SameTeam(n.Actor, other) && TacticalQueries.Visible(n.Actor, other, n.Arg<float>(3), n.Arg<float>(4), n.Arg<int>(5), n.Arg<Vector3>(6), n.Arg<string>(7), n.Arg<bool>(8)));
                if (target != null) n.Relay.Tactics.Remember(n.Actor, target, 10);
                return Found(n, target);
            }, CandidatesArgument, ("layers", typeof(int)), ("tag", typeof(string)), DistanceArgument, AngleArgument, MaskArgument, ("eye", typeof(Vector3)), ("bone", typeof(string)), ("twoDimensional", typeof(bool)));
            Add("Movement/AdvancedHearing", typeof(GameObject), n =>
            {
                var candidates = n.Arg<List<GameObject>>(0);
                if (candidates.Count == 0) candidates = n.Relay.Tactics.Discover(n.Actor, -1, string.Empty, true);
                if (candidates.Count > 128) return Status.Failure;
                var radius = n.Arg<float>(1); var threshold = n.Arg<float>(2); var mask = n.Arg<int>(3); var occlusion = n.Arg<bool>(4);
                if (!(radius > 0 && radius <= 1000) || !(threshold >= 0 && threshold <= 1)) return Status.Failure;
                GameObject target = null; var nearest = float.PositiveInfinity; var point = Vector3.zero;
                foreach (var candidate in candidates)
                {
                    if (candidate == n.Actor || !TacticalPerception.Living(candidate) || n.Relay.Tactics.SameTeam(n.Actor, candidate)) continue;
                    if (!n.Relay.Tactics.TryHear(n.Actor, candidate, radius, threshold, mask, occlusion, out var heard))
                    {
                        heard = candidate.transform.position;
                        if (!TacticalPerception.Heard(n.Actor, candidate, radius, threshold) || occlusion && !TacticalPerception.ClearLine(n.Actor, candidate, n.Actor.transform.position, heard, mask)) continue;
                    }
                    var distance = (heard - n.Actor.transform.position).sqrMagnitude;
                    if (distance >= nearest) continue;
                    nearest = distance; target = candidate; point = heard;
                }
                if (target != null) n.Relay.Tactics.Remember(n.Actor, target, point, 10);
                return Found(n, target);
            }, CandidatesArgument, ("radius", typeof(float)), ThresholdArgument, MaskArgument, ("occlusion", typeof(bool)));
            Add("Movement/InvestigateLastKnown", null, n =>
            {
                if (!n.HasPoint)
                {
                    var timeout = n.Arg<float>(3);
                    if (!(timeout > 0 && timeout <= 60) || !n.Relay.Tactics.Recall(n.Actor, n.Arg<GameObject>(0), out var point)) return Status.Failure;
                    n.Point = point; n.Deadline = Time.unscaledTime + timeout; n.HasPoint = true;
                }
                if (Time.unscaledTime >= n.Deadline) return Status.Failure;
                return Navigate(n, n.Point, 1, 2);
            }, SubjectArgument, SpeedArgument, ArrivalArgument, ("timeout", typeof(float)));
            Add("Deathmatch/Actions/Team/RecallSpecificPosition", typeof(Vector3), n => n.Relay.Tactics.Recall(n.Actor, n.Arg<GameObject>(0), out var point) ? n.Store(point) : Status.Failure, SubjectArgument);
            Add("Movement/EmitNoise", null, n => Test(n.Relay.Tactics.Noise(n.Actor, n.Arg<float>(0), n.Arg<float>(1))), ("radius", typeof(float)), DurationArgument);
            Add("Movement/FindGeometryCover", typeof(Vector3), n =>
            {
                var match = n.Relay.Tactics;
                if (!TacticalQueries.FindCover(n.Actor, n.Arg<GameObject>(0), match, n.Arg<float>(1), n.Arg<float>(2), n.Arg<int>(3), out var point) || !match.ReserveCover(n.Actor, point, n.Arg<float>(2))) return Status.Failure;
                return n.Store(point);
            }, ("threat", typeof(GameObject)), ("radius", typeof(float)), ("spacing", typeof(float)), MaskArgument);
            Add("Movement/GeometryCover", null, n =>
            {
                if (!n.HasPoint)
                {
                    var match = n.Relay.Tactics;
                    if (!TacticalQueries.FindCover(n.Actor, n.Arg<GameObject>(0), match, n.Arg<float>(1), n.Arg<float>(2), n.Arg<int>(3), out var point) || !match.ReserveCover(n.Actor, point, n.Arg<float>(2))) return Status.Failure;
                    n.Point = point; n.HasPoint = true;
                    var actor = n.Actor;
                    n.Cleanup = () => { if (n.CurrentStatus != Status.Success) match.ReleaseCover(actor); };
                }
                return Navigate(n, n.Point, 4, 5);
            }, ("threat", typeof(GameObject)), ("radius", typeof(float)), ("spacing", typeof(float)), MaskArgument, SpeedArgument, ArrivalArgument);
            Add("Movement/HoldGeometryCover", null, HoldGeometryCover, ("threat", typeof(GameObject)), ("radius", typeof(float)), ("spacing", typeof(float)), MaskArgument, SpeedArgument, ArrivalArgument, DurationArgument);
            Add("Deathmatch/Actions/Team/RememberTarget", null, n =>
            {
                var target = n.Arg<GameObject>(0);
                if (!TacticalPerception.Living(target) || !n.Relay.Tactics.HasMember(n.Actor) || n.Relay.Tactics.SameTeam(n.Actor, target)) return Status.Failure;
                n.Relay.Tactics.Remember(n.Actor, target, n.Arg<float>(1)); return Status.Success;
            }, SubjectArgument, DurationArgument);
            Add("Deathmatch/Actions/Team/RecallTarget", typeof(GameObject), n => Found(n, n.Relay.Tactics.Recall(n.Actor, out var target, out _) && TacticalPerception.Living(target) ? target : null));
            Add("Deathmatch/Actions/Team/RecallPosition", typeof(Vector3), n => n.Relay.Tactics.Recall(n.Actor, out _, out var point) ? n.Store(point) : Status.Failure);
            Add("Deathmatch/Actions/Attack/SelectInventoryWeapon", typeof(int), n => SelectInventoryWeapon(n, false), SubjectArgument, GroupArgument, ActionArgument, ("preferredRange", typeof(float)), ("equipTimeout", typeof(float)));
            Add("Deathmatch/Actions/Attack/SelectGrenade", typeof(int), n => SelectInventoryWeapon(n, true), SubjectArgument, GroupArgument, ActionArgument, ("preferredRange", typeof(float)), ("equipTimeout", typeof(float)));
            Add("Deathmatch/Actions/Attack/ReloadEquipped", null, ReloadEquipped, SlotArgument, ActionArgument, ("timeout", typeof(float)));
            Add("Deathmatch/Actions/Attack/FireBurst", null, FireBurst, SubjectArgument, SlotArgument, ActionArgument,
                DistanceArgument, AngleArgument, MaskArgument, OffsetArgument, ("rounds", typeof(int)), ("timeout", typeof(float)), ("reload", typeof(bool)));
            Add("Movement/SeekWithWatchdog", null, SeekWithWatchdog, ("destination", typeof(Vector3)), SpeedArgument, ArrivalArgument,
                ("timeout", typeof(float)), ("stallTime", typeof(float)), ("retries", typeof(int)));
            Add("Deathmatch/Actions/Attack/PreviewGrenade", typeof(Vector3), n =>
            {
                var native = NativeSelf(n);
                var inventory = CharacterReplicationCommands.Inventory(native);
                var slot = n.Arg<int>(1);
                if (slot < 0 || slot >= inventory.SlotCount) return Status.Failure;
                var action = inventory.GetActiveCharacterItem(slot)?.GetItemAction(n.Arg<int>(2)) as ThrowableAction;
                return TacticalProjectile.TryPreview(native, action, n.Arg<GameObject>(0), n.Arg<float>(3), n.Arg<int>(4), out var landing) ? n.Store(landing) : Status.Failure;
            }, SubjectArgument, SlotArgument, ActionArgument, DurationArgument, MaskArgument);
            Add("Deathmatch/Actions/Attack/ThrowGrenadeSafely", null, n =>
            {
                // Use the same native action lifecycle as Attack after validating the authored projectile.
                if (n.Cleanup == null)
                {
                    var native = NativeSelf(n, true);
                    var inventory = CharacterReplicationCommands.Inventory(native);
                    var slot = n.Arg<int>(1);
                    if (slot < 0 || slot >= inventory.SlotCount) return Status.Failure;
                    var action = inventory.GetActiveCharacterItem(slot)?.GetItemAction(n.Arg<int>(2)) as ThrowableAction;
                    var subject = n.Arg<GameObject>(0);
                    if (action == null || action.RemainingAmmoCount <= 0 || !TacticalProjectile.TryPreview(native, action, subject, n.Arg<float>(8), n.Arg<int>(5), out var landing) || !TacticalProjectile.Safe(n.Actor, subject, landing, n.Arg<float>(9), n.Arg<List<GameObject>>(10).Concat(n.Relay.Tactics.Teammates(n.Actor)))) return Status.Failure;
                }
                return Attack(n);
            }, SubjectArgument, SlotArgument, ActionArgument, DistanceArgument, AngleArgument, MaskArgument, OffsetArgument, DurationArgument, ("flightTime", typeof(float)), ("blastRadius", typeof(float)), ("allies", typeof(List<GameObject>)));
            Add("Deathmatch/Actions/Attack/CollectResource", null, CollectResource, SubjectArgument, DistanceArgument);
            Add("Deathmatch/Actions/Team/FindResource", typeof(GameObject), n => Found(n, TacticalPerception.Nearest(n.Actor, n.Relay.Tactics.Resources(n.Arg<string>(0)), other => true)), ("kind", typeof(string)));
            Add("Deathmatch/Conditions/Attack/IsGrenadeSafe", null, n =>
            {
                var subject = n.Arg<GameObject>(0); var radius = n.Arg<float>(1);
                if (!TacticalPerception.Living(subject) || radius <= 0 || radius > 100 || n.Relay.Tactics.SameTeam(n.Actor, subject)) return Status.Failure;
                if (Vector3.Distance(n.Actor.transform.position, subject.transform.position) <= radius) return Status.Failure;
                var allies = n.Arg<List<GameObject>>(2).Concat(n.Relay.Tactics.Teammates(n.Actor));
                return Test(!allies.Any(ally => TacticalPerception.Living(ally) && Vector3.Distance(ally.transform.position, subject.transform.position) <= radius));
            }, SubjectArgument, ("blastRadius", typeof(float)), ("allies", typeof(List<GameObject>)));
        }

        /// <summary>Maintains an exclusive cover reservation, periodically reevaluating exposure and reachability.</summary>
        private static Status HoldGeometryCover(CoreTaskNode node)
        {
            var actor = node.Actor;
            var threat = node.Arg<GameObject>(0);
            var duration = node.Arg<float>(6);
            var match = node.Relay.Tactics;
            if (!TacticalPerception.Living(threat) || threat == actor || match.SameTeam(actor, threat) || duration <= 0 || duration > 600) return Status.Failure;
            if (node.Cleanup == null)
            {
                node.Subject = threat;
                node.Deadline = Time.unscaledTime + duration;
                node.Cleanup = () => match.ReleaseCover(actor);
            }
            if (node.Subject != threat) return Status.Failure;
            if (Time.unscaledTime >= node.Deadline) return Status.Success;
            // Reevaluate at most twice per second; native navigation continues between checks.
            var tick = Mathf.FloorToInt(Time.unscaledTime * 2);
            if (!node.HasPoint || node.Cursor != tick)
            {
                node.Cursor = tick;
                if (!node.HasPoint || !match.CoverAvailable(actor, node.Point, node.Arg<float>(2)) || TacticalPerception.ClearLine(actor, threat, node.Point + Vector3.up * 0.9f, threat.transform.position + Vector3.up * 1.5f, node.Arg<int>(3)))
                {
                    match.ReleaseCover(actor);
                    if (!TacticalQueries.FindCover(actor, threat, match, node.Arg<float>(1), node.Arg<float>(2), node.Arg<int>(3), out var point) || !match.ReserveCover(actor, point, node.Arg<float>(2))) return Status.Failure;
                    node.Point = point; node.HasPoint = true;
                    node.Motion?.ResetGoal();
                }
            }
            return Maintain(node, node.Point, 4, 5);
        }

        /// <summary>Scores all instantiated owned shootable items and requests the best valid native item set.</summary>
        private static Status SelectInventoryWeapon(CoreTaskNode n, bool throwable)
        {
            var native = NativeSelf(n, true);
            var inventory = CharacterReplicationCommands.Inventory(native);
            var manager = native.GetComponent<ItemSetManager>();
            var subject = n.Arg<GameObject>(0); var group = n.Arg<int>(1); var action = n.Arg<int>(2);
            var preferred = n.Arg<float>(3); var timeout = n.Arg<float>(4);
            if (!TacticalPerception.Living(subject) || n.Relay.Tactics.SameTeam(n.Actor, subject) || group < 0 || group >= manager.CategoryCount || action < 0 || preferred <= 0 || preferred > 1000 || timeout <= 0 || timeout > 30) return Status.Failure;
            if (n.HasPoint)
            {
                if (inventory.GetActiveCharacterItem(n.Cursor)?.GetItemAction(action) is CharacterItemAction active && active.CharacterItem.gameObject == n.Subject && (throwable ? active is ThrowableAction : active is ShootableAction) && !(manager.GetActiveItemSet(group)?.EquipUnequip?.IsActive ?? false)) return n.Store(n.Cursor);
                return Time.unscaledTime >= n.Deadline ? Status.Failure : Status.Running;
            }
            if (n.Relay.CombatOwner != null || (native.ItemAbilities ?? Array.Empty<ItemAbility>()).Any(a => a != null && a.IsActive)) return Status.Failure;
            manager.UpdateItemSets();
            CharacterItem chosen = null; ItemSet chosenSet = null; var best = float.NegativeInfinity;
            var range = Vector3.Distance(n.Actor.transform.position, subject.transform.position);
            foreach (var identifier in inventory.GetAllItemIdentifiers().Take(256))
            {
                if (identifier == null || inventory.GetItemIdentifierAmount(identifier) <= 0) continue;
                var set = manager.GetItemSet(identifier, group, true);
                if (set == null || !set.Enabled || !set.IsValid || (!set.Active && !set.CanSwitchTo) || set.EquipUnequip == null) continue;
                for (var slot = 0; slot < inventory.SlotCount; slot++)
                {
                    var item = inventory.GetCharacterItem(identifier, slot);
                    if (item == null) continue;
                    var candidate = item.GetItemAction(action);
                    long ammo; float rate, effectiveRange, ready;
                    if (throwable)
                    {
                        if (!(candidate is ThrowableAction grenade) || grenade.MainAmmoModule == null || grenade.MainProjectileModule == null) continue;
                        ammo = grenade.RemainingAmmoCount; rate = Mathf.Max(0.01f, grenade.UseRate); effectiveRange = preferred; ready = 0;
                    }
                    else
                    {
                        if (!(candidate is ShootableAction weapon) || weapon.MainClipModule == null || weapon.MainAmmoModule == null) continue;
                        ammo = (long)weapon.ClipRemainingCount + weapon.AmmoRemainingCount;
                        rate = Mathf.Max(0.01f, weapon.UseRate);
                        effectiveRange = weapon.MainShooterModule is HitscanShooter hitscan ? Mathf.Min(preferred, Mathf.Max(0.1f, hitscan.HitscanFireRange)) : preferred;
                        if (weapon.MainShooterModule is HitscanShooter ray && range > ray.HitscanFireRange) continue;
                        ready = weapon.ClipRemainingCount > 0 ? 2 : 0;
                    }
                    if (ammo <= 0) continue;
                    var damage = CharacterInventory.DamageEffects(candidate).Where(effect => !effect.UseContextData).Select(effect => Mathf.Max(0, effect.DamageAmount)).DefaultIfEmpty(1).Sum();
                    // Native module statistics inform a policy estimate, not exact DPS or projectile range.
                    var score = Mathf.Log(1 + Mathf.Min((float)ammo, 10000)) * 2 + Mathf.Log(1 + damage / rate) - Mathf.Abs(range - effectiveRange) / Mathf.Max(1, effectiveRange) + ready + (set.Active ? 0.5f : 0);
                    if (float.IsNaN(score) || float.IsInfinity(score) || score <= best) continue;
                    best = score; chosen = item; chosenSet = set;
                }
            }
            if (chosen == null) return Status.Failure;
            if (inventory.GetActiveCharacterItem(chosen.SlotID) == chosen) return n.Store(chosen.SlotID);
            var equip = chosenSet.EquipUnequip;
            if (!equip.StartEquipUnequip(chosenSet.Index, false, false)) return Status.Failure;
            n.Relay.CombatOwner = n;
            n.Cleanup = () =>
            {
                try { if (n.CurrentStatus != Status.Success && native != null && n.Relay.CanCleanUp && equip.IsActive) native.TryStopAbility(equip, true); }
                finally { if (n.Relay.CombatOwner == n) n.Relay.CombatOwner = null; }
            };
            n.Subject = chosen.gameObject; n.Cursor = chosen.SlotID; n.Deadline = Time.unscaledTime + timeout; n.HasPoint = true;
            return Status.Running;
        }
        /// <summary>Requests one native reload and waits for the owned ability to finish.</summary>
        private static Status ReloadEquipped(CoreTaskNode n)
        {
            var native = NativeSelf(n, true);
            var slot = n.Arg<int>(0); var action = n.Arg<int>(1); var timeout = n.Arg<float>(2);
            if (timeout <= 0 || timeout > 30) return Status.Failure;
            var weapon = Weapon(n, 0, 1);
            if (weapon == null || weapon.AmmoRemainingCount <= 0 && weapon.ClipRemainingCount <= 0) return Status.Failure;
            var reload = (native.ItemAbilities ?? Array.Empty<ItemAbility>()).OfType<Reload>().Where(a => a.ActionID == action && (a.SlotID == slot || a.SlotID == -1)).OrderByDescending(a => a.SlotID == slot).FirstOrDefault();
            if (reload == null) return Status.Failure;
            if (n.Cleanup == null)
            {
                if (reload.IsActive || n.Relay.CombatOwner != null) return Status.Failure;
                if (!CharacterReplicationCommands.Combat<Reload>(native, slot, action, true)) return weapon.ClipRemainingCount > 0 ? Status.Success : Status.Failure;
                n.Subject = weapon.CharacterItem.gameObject;
                n.Relay.CombatOwner = n;
                n.Deadline = Time.unscaledTime + timeout;
                n.Cleanup = () =>
                {
                    try { if (native != null && n.Relay.CanCleanUp && reload.IsActive) native.TryStopAbility(reload, true); }
                    finally { if (n.Relay.CombatOwner == n) n.Relay.CombatOwner = null; }
                };
                return Status.Running;
            }
            if (n.Subject != weapon.CharacterItem.gameObject || Time.unscaledTime >= n.Deadline) return Status.Failure;
            return reload.IsActive ? Status.Running : Test(weapon.ClipRemainingCount > 0);
        }

        private static Status CollectResource(CoreTaskNode n)
        {
            var target = n.Arg<GameObject>(0); var radius = n.Arg<float>(1);
            if (target == null || radius <= 0 || radius > 20) return Status.Failure;
            // Native collection can despawn entities and emit callbacks: defer it outside the native graph stack.
            var record = n.Services.Record(target);
            return n.Services.Defer(n, () => record.Alive && n.Relay.Tactics.CollectResource(n.Actor, record.Object, radius) ? Status.Success : Status.Failure);
        }

    }
}
