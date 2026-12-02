using System;
using System.Collections.Generic;
using Horizen.Gameplay.Behaviors.Tasks;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Items.Actions;
using Opsive.UltimateCharacterController.Items.Actions.Modules.Throwable;
using Opsive.UltimateCharacterController.Objects;
using UnityEngine;

namespace Horizen.Gameplay.Behaviors.Tactics
{
    /// <summary>Conservative game-only preview of an authored throwable; never spawns or mutates the projectile.</summary>
    internal static class TacticalProjectile
    {
        [ThreadStatic] private static RaycastHit[] hits;

        internal static bool TryPreview(UltimateCharacterLocomotion actor, ThrowableAction action, GameObject target, float seconds, int mask, out Vector3 landing)
        {
            landing = default;
            if (actor == null || action == null || !TacticalPerception.Living(target) || seconds <= 0 || seconds > 5 || actor.GetComponent<LocalLookSource>() == null) return false;
            var thrower = action.MainThrowerModule as ProjectileThrower;
            var spawn = action.MainProjectileModule as SpawnProjectile;
            var trajectory = spawn?.ThrownObject == null ? null : spawn.ThrownObject.GetComponent<TrajectoryObject>();
            if (thrower == null || trajectory == null || !thrower.ThrowInLookSourceDirection || trajectory.Mass <= 0 || trajectory.StartVelocityMultiplier <= 0 || trajectory.Speed <= 0) return false;
            var location = thrower.GetTrajectoryLocation();
            if (location == null) return false;
            var position = location.TransformPoint(thrower.TrajectoryOffset);
            var look = target.transform.position - position;
            if (look.sqrMagnitude < 0.001f || Vector3.Cross(look, actor.Up).sqrMagnitude < 0.001f) return false;
            // Estimate the authored Unity trajectory assuming unit trigger force and unchanged character motion.
            var velocity = (Quaternion.LookRotation(look.normalized, actor.Up) * thrower.Velocity + actor.transform.forward * actor.LocalVelocity.z) / (trajectory.Mass * trajectory.StartVelocityMultiplier);
            if (velocity.sqrMagnitude > 1000000 || float.IsNaN(velocity.sqrMagnitude)) return false;
            var buffer = hits ??= new RaycastHit[64];
            var steps = Mathf.Clamp(Mathf.CeilToInt(seconds / 0.05f), 1, 100);
            var dt = seconds / steps;
            for (var i = 0; i < steps; i++)
            {
                velocity -= actor.Up * trajectory.GravityMagnitude * dt;
                velocity *= Mathf.Clamp01(1 - trajectory.Damping * dt);
                var delta = velocity * trajectory.Speed * dt;
                if (delta.sqrMagnitude < 0.000001f) { landing = position; return true; }
                var count = UnityEngine.Physics.RaycastNonAlloc(position, delta.normalized, buffer, delta.magnitude, mask & trajectory.ImpactLayers.value, QueryTriggerInteraction.Ignore);
                if (count >= buffer.Length) return false;
                var nearest = float.PositiveInfinity;
                for (var j = 0; j < count; j++)
                {
                    var hit = buffer[j];
                    if (hit.collider == null || hit.collider.transform.IsChildOf(actor.transform) || hit.distance >= nearest) continue;
                    nearest = hit.distance; landing = hit.point;
                }
                if (nearest < float.PositiveInfinity) return true;
                position += delta;
            }
            landing = position;
            return true;
        }

        internal static bool Safe(GameObject actor, GameObject target, Vector3 point, float radius, IEnumerable<GameObject> allies)
        {
            if (radius <= 0 || radius > 100 || !TacticalPerception.Living(target) || Vector3.Distance(point, target.transform.position) > radius || Vector3.Distance(point, actor.transform.position) <= radius) return false;
            foreach (var ally in allies)
                if (TacticalPerception.Living(ally) && Vector3.Distance(point, ally.transform.position) <= radius) return false;
            return true;
        }
    }
}
