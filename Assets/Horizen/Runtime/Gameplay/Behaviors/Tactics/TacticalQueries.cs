using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Horizen.Gameplay.Behaviors.Tasks;

namespace Horizen.Gameplay.Behaviors.Tactics
{
    /// <summary>Bounded physics, navigation and perception queries for native tactical nodes.</summary>
    internal static class TacticalQueries
    {
        [ThreadStatic] private static RaycastHit2D[] hits2D;
        internal static bool Visible(GameObject actor, GameObject target, float range, float angle, int mask, Vector3 eye, string bone, bool twoDimensional)
        {
            if (actor == null || !TacticalPerception.Living(target) || actor == target || range < 0 || range > 1000 || angle < 0 || angle > 360) return false;
            var origin = actor.transform.TransformPoint(eye);
            var point = target.transform.position;
            if (!string.IsNullOrEmpty(bone))
            {
                var transform = target.transform.Find(bone);
                if (transform == null && Enum.TryParse<HumanBodyBones>(bone, false, out var humanBone) && (int)humanBone >= (int)HumanBodyBones.Hips && (int)humanBone < (int)HumanBodyBones.LastBone)
                {
                    var animator = target.GetComponentInChildren<Animator>();
                    if (animator != null && animator.isHuman) transform = animator.GetBoneTransform(humanBone);
                }
                if (transform == null) return false;
                point = transform.position;
            }
            var delta = point - origin;
            if (!twoDimensional)
                return delta.sqrMagnitude <= range * range && Vector3.Angle(actor.transform.forward, delta) <= angle * 0.5f && TacticalPerception.ClearLine(actor, target, origin, point, mask);
            var direction = (Vector2)delta;
            if (direction.sqrMagnitude > range * range || Vector2.Angle(actor.transform.right, direction) > angle * 0.5f) return false;
            if (direction.sqrMagnitude < 0.000001f) return true;
            var buffer = hits2D ??= new RaycastHit2D[128];
            var filter = new ContactFilter2D { useLayerMask = true, layerMask = mask, useTriggers = false };
            var count = Physics2D.Raycast(origin, direction.normalized, filter, buffer, direction.magnitude);
            if (count >= buffer.Length) return false;
            for (var i = 0; i < count; i++)
            {
                var hit = buffer[i].collider;
                if (hit == null || hit.transform.IsChildOf(actor.transform) || hit.transform.IsChildOf(target.transform)) continue;
                return false;
            }
            return true;
        }

        /// <summary>Samples reachable points around the actor and scores occluded, unoccupied cover.</summary>
        internal static bool FindCover(GameObject actor, GameObject threat, TacticalMatch match, float radius, float spacing, int mask, out Vector3 cover)
        {
            cover = default;
            if (actor == null || !TacticalPerception.Living(threat) || threat == actor || radius < 1 || radius > 100 || spacing < 0.2f || spacing > 10) return false;
            var agent = actor.GetComponent<NavMeshAgent>();
            if (agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh) return false;
            var filter = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };
            var path = new NavMeshPath();
            var best = float.PositiveInfinity;
            var found = false;
            var origin = actor.transform.position;
            var enemyEye = threat.transform.position + Vector3.up * 1.5f;
            for (var ring = 1; ring <= 3; ring++)
            {
                for (var i = 0; i < 12; i++)
                {
                    var angle = i * Mathf.PI / 6;
                    var sample = origin + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * (radius * ring / 3);
                    if (!NavMesh.SamplePosition(sample, out var hit, Mathf.Min(2, radius / 3), filter)) continue;
                    var point = hit.position;
                    if (!match.CoverAvailable(actor, point, spacing)) continue;
                    if (TacticalPerception.ClearLine(actor, threat, point + Vector3.up * 0.9f, enemyEye, mask)) continue;
                    if (!agent.CalculatePath(point, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                    var corners = path.corners; var length = 0f;
                    for (var j = 1; j < corners.Length; j++) length += Vector3.Distance(corners[j - 1], corners[j]);
                    if (length >= best) continue;
                    best = length; cover = point; found = true;
                }
            }
            return found;
        }

        /// <summary>Provides separation steering around neighbors while retaining native navigation.</summary>
        internal static Vector3 Avoid(GameObject actor, Vector3 goal, IEnumerable<GameObject> neighbors, float radius)
        {
            var separation = Vector3.zero;
            foreach (var other in neighbors)
            {
                if (!TacticalPerception.Living(other) || other == actor) continue;
                var delta = actor.transform.position - other.transform.position;
                delta.y = 0;
                var distance = delta.magnitude;
                if (distance < radius && distance > 0.001f) separation += delta.normalized * (radius - distance);
            }
            return goal + Vector3.ClampMagnitude(separation, radius);
        }
    }
}
