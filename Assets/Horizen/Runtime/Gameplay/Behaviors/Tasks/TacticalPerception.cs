using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Opsive.UltimateCharacterController.Traits;

namespace Horizen.Gameplay.Behaviors.Tasks
{
    /// <summary>Bounded perception over explicit game-provided candidates, with native physics occlusion.</summary>
    internal static class TacticalPerception
    {
        [ThreadStatic] private static RaycastHit[] rayBuffer;
        internal static bool Living(GameObject target)
        {
            if (target == null || !target.activeInHierarchy) return false;
            var health = target.GetComponent<Health>();
            return health == null || health.IsAlive();
        }

        internal static bool Visible(GameObject actor, GameObject target, float range, float angle, int mask, Vector3 offset)
        {
            if (!Living(actor) || !Living(target) || target == actor || !(range >= 0 && range <= 10000) || !(angle >= 0 && angle <= 360)) return false;
            var origin = actor.transform.position + offset;
            var delta = target.transform.position + offset - origin;
            if (delta.sqrMagnitude > range * range || Vector3.Angle(actor.transform.forward, delta) > angle * 0.5f) return false;
            return ClearLine(actor, target, origin, target.transform.position + offset, mask);
        }

        internal static bool ClearLine(GameObject actor, GameObject target, Vector3 from, Vector3 to, int mask)
        {
            if (actor == null || !actor.scene.IsValid() || target != null && actor.scene.GetPhysicsScene() != target.scene.GetPhysicsScene()) return false;
            var physics = actor.scene.GetPhysicsScene();
            if (!physics.IsValid()) return false;
            var delta = to - from;
            if (float.IsNaN(delta.sqrMagnitude) || float.IsInfinity(delta.sqrMagnitude)) return false;
            if (delta.sqrMagnitude < 0.000001f) return true;
            var hits = rayBuffer ??= new RaycastHit[256];
            var count = physics.Raycast(from, delta.normalized, hits, delta.magnitude, mask, QueryTriggerInteraction.Ignore);
            if (count == hits.Length) return false;
            for (var i = 0; i < count; i++)
            {
                var hit = hits[i];
                if (hit.collider == null || hit.collider.transform.IsChildOf(actor.transform) || (target != null && hit.collider.transform.IsChildOf(target.transform))) continue;
                return false;
            }
            return true;
        }

        internal static GameObject Nearest(GameObject actor, List<GameObject> candidates, Func<GameObject, bool> filter)
        {
            if (candidates == null || candidates.Count > 128) throw new ArgumentException("Expected at most 128 candidates.");
            GameObject best = null;
            var distance = float.PositiveInfinity;
            foreach (var candidate in candidates)
            {
                if (candidate == actor || !Living(candidate) || !filter(candidate)) continue;
                var current = (candidate.transform.position - actor.transform.position).sqrMagnitude;
                if (current >= distance) continue;
                distance = current;
                best = candidate;
            }
            return best;
        }

        internal static Vector3 Predict(GameObject target, float seconds)
        {
            var body = target.GetComponent<Rigidbody>();
            var locomotion = target.GetComponent<Opsive.UltimateCharacterController.Character.UltimateCharacterLocomotion>();
            var agent = target.GetComponent<NavMeshAgent>();
            var velocity = locomotion != null ? locomotion.Velocity : body != null ? body.linearVelocity : agent != null ? agent.velocity : Vector3.zero;
            return target.transform.position + Vector3.ClampMagnitude(velocity * Mathf.Clamp(seconds, 0, 5), 100);
        }

        internal static bool Heard(GameObject listener, GameObject candidate, float radius, float threshold)
        {
            if (!Living(listener) || !Living(candidate) || !(radius > 0 && radius <= 1000) || !(threshold >= 0 && threshold <= 1)) return false;
            var distance = Vector3.Distance(listener.transform.position, candidate.transform.position);
            if (distance > radius || radius <= 0 || threshold < 0) return false;
            foreach (var source in candidate.GetComponentsInChildren<AudioSource>())
                if (source.isPlaying && !source.mute && source.volume / Mathf.Max(1, distance * distance) >= threshold) return true;
            return false;
        }

        internal static GameObject Cover(GameObject actor, GameObject threat, List<GameObject> points, int mask, Func<GameObject, bool> available = null)
        {
            if (!Living(threat)) return null;
            return Nearest(actor, points, point =>
            {
                if (available != null && !available(point)) return false;
                var from = point.transform.position + Vector3.up;
                return !ClearLine(actor, threat, from, threat.transform.position + Vector3.up, mask);
            });
        }
    }
}
