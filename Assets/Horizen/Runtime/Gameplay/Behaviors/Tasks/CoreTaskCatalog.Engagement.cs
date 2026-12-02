using System;
using Horizen.Networking.Characters;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Character.Abilities.Items;
using Opsive.UltimateCharacterController.Items.Actions;
using UnityEngine;
using Status = Unity.Behavior.Node.Status;

namespace Horizen.Gameplay.Behaviors.Tasks
{
    internal static partial class CoreTaskCatalog
    {
        private sealed class BurstState
        {
            internal GameObject Target;
            internal ShootableAction Weapon;
            internal Use Use;
            internal Reload Reload;
            internal bool OwnUse, OwnReload, Reloading;
            internal int Remaining, LastClip;
            internal float NextUse, Deadline;
        }

        /// <summary>Engages one visible target through an exclusive native shootable ability and optional reload.</summary>
        private static Status FireBurst(CoreTaskNode node)
        {
            var native = NativeSelf(node, true);
            var target = node.Arg<GameObject>(0);
            var slot = node.Arg<int>(1); var action = node.Arg<int>(2);
            var count = node.Arg<int>(7); var timeout = node.Arg<float>(8);
            if (count < 1 || count > 64 || !(timeout > 0 && timeout <= 30) ||
                node.Relay.Tactics.SameTeam(node.Actor, target) || !TacticalPerception.Visible(node.Actor, target, node.Arg<float>(3), node.Arg<float>(4), node.Arg<int>(5), node.Arg<Vector3>(6))) return Status.Failure;
            var inventory = CharacterReplicationCommands.Inventory(native);
            if (slot < 0 || slot >= inventory.SlotCount || action < 0) return Status.Failure;
            var weapon = inventory.GetActiveCharacterItem(slot)?.GetItemAction(action) as ShootableAction;
            if (weapon == null || weapon.MainClipModule == null || weapon.MainAmmoModule == null || !(weapon.UseRate >= 0 && weapon.UseRate <= 30)) return Status.Failure;
            var state = node.TaskState as BurstState;
            if (state == null)
            {
                var look = native.GetComponent<LocalLookSource>();
                if (look == null || node.Relay.CombatOwner != null || native.ActiveItemAbilityCount != 0) return Status.Failure;
                var use = CharacterReplicationCommands.ResolveCombatAbility(native, slot, action, typeof(Use)) as Use;
                var reload = node.Arg<bool>(9) ? CharacterReplicationCommands.ResolveCombatAbility(native, slot, action, typeof(Reload)) as Reload : null;
                if (use == null || use.IsActive || reload?.IsActive == true) return Status.Failure;
                var previousTarget = look.Target;
                var aimedAt = target.transform;
                state = new BurstState { Target = target, Weapon = weapon, Use = use, Reload = reload, LastClip = weapon.ClipRemainingCount,
                    Remaining = count, NextUse = Time.unscaledTime, Deadline = Time.unscaledTime + timeout };
                var owned = state;
                node.TaskState = state;
                node.Relay.CombatOwner = node;
                node.Cleanup = () =>
                {
                    try
                    {
                        if (native != null && node.Relay.CanCleanUp)
                        {
                            if (owned.OwnUse && owned.Use.IsActive) native.TryStopAbility(owned.Use, true);
                            if (owned.OwnReload && owned.Reload.IsActive) native.TryStopAbility(owned.Reload, true);
                            if (look != null && look.Target == aimedAt) look.Target = previousTarget;
                        }
                    }
                    finally { if (node.Relay.CombatOwner == node) node.Relay.CombatOwner = null; }
                };
                look.Target = aimedAt;
            }
            if (state.Target != target || state.Weapon != weapon || Time.unscaledTime >= state.Deadline) return Status.Failure;
            if (state.Reloading)
            {
                if (state.Reload.IsActive) return Status.Running;
                state.OwnReload = false;
                state.Reloading = false;
                state.LastClip = weapon.ClipRemainingCount;
                if (state.LastClip <= 0) return Status.Failure;
            }
            else
            {
                var clip = weapon.ClipRemainingCount;
                // Native consumption is the only firing evidence. Never synthesize a hit, damage or ammo write.
                if (clip > state.LastClip) return Status.Failure;
                state.Remaining -= state.LastClip - clip;
                state.LastClip = clip;
                if (state.Remaining <= 0) return Status.Success;
            }
            if (weapon.ClipRemainingCount <= 0)
            {
                if (state.OwnUse && state.Use.IsActive && !native.TryStopAbility(state.Use, true)) return Status.Failure;
                state.OwnUse = false;
                if (state.Reload == null || state.Reload.IsActive || weapon.AmmoRemainingCount <= 0 || native.ActiveItemAbilityCount != 0) return Status.Failure;
                if (!native.TryStartAbility(state.Reload, false)) return Status.Failure;
                state.OwnReload = true;
                state.Reloading = true;
                return Status.Running;
            }
            if (state.Use.IsActive) return state.OwnUse ? Status.Running : Status.Failure;
            state.OwnUse = false;
            if (native.ActiveItemAbilityCount != 0) return Status.Failure;
            if (Time.unscaledTime < state.NextUse) return Status.Running;
            state.NextUse = Time.unscaledTime + Mathf.Clamp(weapon.UseRate, 0.05f, 5);
            if (!native.TryStartAbility(state.Use, false)) return Status.Failure;
            state.OwnUse = true;
            return Status.Running;
        }

        private sealed class ProgressWatchdog
        {
            internal Vector3 Goal, Position;
            internal float Deadline, NextCheck;
            internal int Retries;
        }

        /// <summary>Uses native navigation, bounded retries and a progress deadline without teleporting a stuck actor.</summary>
        private static Status SeekWithWatchdog(CoreTaskNode node)
        {
            var destination = node.Arg<Vector3>(0);
            var timeout = node.Arg<float>(3); var stall = node.Arg<float>(4); var retries = node.Arg<int>(5);
            if (!(timeout > 0 && timeout <= 600) || !(stall >= 0.5f && stall <= 30) || retries < 0 || retries > 8 || float.IsNaN(destination.sqrMagnitude) || float.IsInfinity(destination.sqrMagnitude)) return Status.Failure;
            var state = node.TaskState as ProgressWatchdog;
            if (state == null)
            {
                state = new ProgressWatchdog { Goal = destination, Position = node.Actor.transform.position,
                    Deadline = Time.unscaledTime + timeout, NextCheck = Time.unscaledTime + stall, Retries = retries };
                node.TaskState = state;
            }
            if (Time.unscaledTime >= state.Deadline || (destination - state.Goal).sqrMagnitude > 0.0625f) return Status.Failure;
            var motion = TacticalMotion.Get(node);
            var status = motion.Navigate(state.Goal, node.Arg<float>(1), node.Arg<float>(2));
            if (status == Status.Success) return status;
            if (status == Status.Failure || Time.unscaledTime >= state.NextCheck)
            {
                var position = node.Actor.transform.position;
                if (status == Status.Failure || (position - state.Position).sqrMagnitude < 0.01f)
                {
                    if (state.Retries-- <= 0) return Status.Failure;
                    motion.ResetGoal();
                }
                state.Position = position;
                state.NextCheck = Time.unscaledTime + stall;
            }
            return Status.Running;
        }
    }
}
