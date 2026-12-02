using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Gameplay.Behaviors.Tactics;
using UnityEngine;
using UnityEngine.AI;
using Status = Unity.Behavior.Node.Status;

namespace Horizen.Gameplay.Behaviors.Tasks
{
    internal static partial class CoreTaskCatalog
    {
        private const string MovementPrefix = "Movement/";
        private static readonly (string, Type) TargetArgument = ("target", typeof(GameObject));
        private static readonly (string, Type) CandidatesArgument = ("candidates", typeof(List<GameObject>));
        private static readonly (string, Type) SpeedArgument = ("speed", typeof(float));
        private static readonly (string, Type) ArrivalArgument = ("arrival", typeof(float));
        private static readonly (string, Type) MaskArgument = ("mask", typeof(int));

        /// <summary>Registers concrete Movement Pack task equivalents with typed native operands.</summary>
        private static void RegisterMovement()
        {
            Add(MovementPrefix + "WithinDistance", typeof(GameObject), n =>
            {
                var target = TacticalPerception.Nearest(n.Actor, n.Arg<List<GameObject>>(0), other =>
                    Vector3.Distance(n.Actor.transform.position, other.transform.position) <= n.Arg<float>(1) &&
                    (!n.Arg<bool>(2) || TacticalPerception.ClearLine(n.Actor, other, n.Actor.transform.position + Vector3.up, other.transform.position + Vector3.up, n.Arg<int>(3))));
                return Found(n, target);
            }, CandidatesArgument, ("distance", typeof(float)), ("lineOfSight", typeof(bool)), MaskArgument);
            Add(MovementPrefix + "CanSeeObject", typeof(GameObject), n => Found(n, See(n, 0, 1, 2, 3, 4)), CandidatesArgument, ("distance", typeof(float)), ("angle", typeof(float)), MaskArgument, ("offset", typeof(Vector3)));
            Add(MovementPrefix + "CanHearObject", typeof(GameObject), n => Found(n, TacticalPerception.Nearest(n.Actor, n.Arg<List<GameObject>>(0), other => TacticalPerception.Heard(n.Actor, other, n.Arg<float>(1), n.Arg<float>(2)))), CandidatesArgument, ("radius", typeof(float)), ("threshold", typeof(float)));
            Add(MovementPrefix + "Seek", null, n => Navigate(n, n.Arg<Vector3>(0), 1, 2), ("destination", typeof(Vector3)), SpeedArgument, ArrivalArgument);
            Add(MovementPrefix + "MoveTowards", null, n => TacticalMotion.Get(n, false).MoveTowards(n.Arg<Vector3>(0), n.Arg<float>(1), n.Arg<float>(2)), ("destination", typeof(Vector3)), SpeedArgument, ArrivalArgument);
            Add(MovementPrefix + "RotateTowards", null, n => TacticalMotion.Get(n, false).Rotate(n.Arg<Vector3>(0) - n.Actor.transform.position, n.Arg<float>(1), n.Arg<float>(2)), ("position", typeof(Vector3)), ("degreesPerSecond", typeof(float)), ("tolerance", typeof(float)));
            Add(MovementPrefix + "Follow", null, n =>
            {
                var target = n.Arg<GameObject>(0);
                if (!TacticalPerception.Living(target) || target == n.Actor) return Status.Failure;
                var status = Navigate(n, target.transform.position, 1, 2);
                if (status == Status.Success) { n.Motion.Dispose(); n.Motion = null; return Status.Running; }
                return status;
            }, ("subject", typeof(GameObject)), SpeedArgument, ArrivalArgument);
            Add(MovementPrefix + "Pursue", null, n =>
            {
                var subject = n.Arg<GameObject>(0);
                if (!TacticalPerception.Living(subject) || subject == n.Actor) return Status.Failure;
                if (Vector3.Distance(n.Actor.transform.position, subject.transform.position) <= n.Arg<float>(2)) return Status.Success;
                var status = Navigate(n, TacticalPerception.Predict(subject, n.Arg<float>(3)), 1, 2);
                if (status == Status.Success) { n.Motion.ResetGoal(); return Status.Running; }
                return status;
            }, ("subject", typeof(GameObject)), SpeedArgument, ArrivalArgument, ("prediction", typeof(float)));
            foreach (var mode in new[] { "Flee", "Evade" })
            {
                Add(MovementPrefix + mode, null, n =>
                {
                    var subject = n.Arg<GameObject>(0);
                    if (!TacticalPerception.Living(subject) || subject == n.Actor) return Status.Failure;
                    var threat = mode == "Evade" ? TacticalPerception.Predict(subject, n.Arg<float>(4)) : subject.transform.position;
                    var origin = n.Actor.transform.position;
                    var away = origin - threat;
                    if (away.magnitude >= n.Arg<float>(3)) return Status.Success;
                    var goal = threat + (away.sqrMagnitude < 0.001f ? -n.Actor.transform.forward : away.normalized) * (n.Arg<float>(3) + n.Arg<float>(2));
                    return Navigate(n, goal, 1, 2);
                }, ("subject", typeof(GameObject)), SpeedArgument, ArrivalArgument, ("distance", typeof(float)), ("prediction", typeof(float)));
            }
            Add(MovementPrefix + "Patrol", null, Patrol, ("waypoints", typeof(List<GameObject>)), SpeedArgument, ArrivalArgument, ("pause", typeof(float)), ("random", typeof(bool)));
            Add(MovementPrefix + "Wander", null, n => Wander(n, 0, 1, 2, 3), SpeedArgument, ArrivalArgument, ("radius", typeof(float)), ("pause", typeof(float)));
            Add(MovementPrefix + "Search", typeof(GameObject), n =>
            {
                var found = See(n, 0, 1, 2, 3, 4);
                if (found == null) found = TacticalPerception.Nearest(n.Actor, n.Arg<List<GameObject>>(0), other => TacticalPerception.Heard(n.Actor, other, n.Arg<float>(5), n.Arg<float>(6)));
                return found != null ? n.Store(found) : Wander(n, 7, 8, 9, 10);
            }, CandidatesArgument, ("distance", typeof(float)), ("angle", typeof(float)), MaskArgument, ("offset", typeof(Vector3)), ("hearingRadius", typeof(float)), ("threshold", typeof(float)), SpeedArgument, ArrivalArgument, ("radius", typeof(float)), ("pause", typeof(float)));
            Add(MovementPrefix + "Cover", null, n =>
            {
                var point = TacticalPerception.Cover(n.Actor, n.Arg<GameObject>(0), n.Arg<List<GameObject>>(1), n.Arg<int>(2), n.Relay.CanReserveCover);
                if (point == null || !n.Relay.ReserveCover(point)) return Status.Failure;
                var status = Navigate(n, point.transform.position, 3, 4);
                if (status == Status.Failure) n.Relay.ReleaseCover();
                return status;
            }, ("threat", typeof(GameObject)), ("points", typeof(List<GameObject>)), MaskArgument, SpeedArgument, ArrivalArgument);
            Add(MovementPrefix + "LeaderFollow", null, n =>
            {
                var leader = n.Arg<GameObject>(0);
                if (!TacticalPerception.Living(leader) || leader == n.Actor) return Status.Failure;
                return Maintain(n, TacticalQueries.Avoid(n.Actor, leader.transform.position - leader.transform.forward * n.Arg<float>(3), n.Relay.Tactics.Teammates(n.Actor), Mathf.Max(0.5f, n.Arg<float>(2))), 1, 2);
            }, ("leader", typeof(GameObject)), SpeedArgument, ArrivalArgument, ("behind", typeof(float)));
            Add(MovementPrefix + "Queue", null, n =>
            {
                var leader = n.Arg<GameObject>(0);
                if (!TacticalPerception.Living(leader) || leader == n.Actor) return Status.Failure;
                var index = n.Arg<int>(3);
                if (index < 0 || index > 128 || n.Arg<float>(4) <= 0) return Status.Failure;
                if (index == 0)
                {
                    if (n.Subject != leader)
                    {
                        n.Cleanup?.Invoke(); n.Subject = leader;
                        var actor = n.Actor; var match = n.Relay.Tactics;
                        n.Cleanup = () => match.LeaveQueue(actor, leader);
                    }
                    index = n.Relay.Tactics.JoinQueue(n.Actor, leader);
                    if (index < 1) return Status.Failure;
                }
                else if (n.Cleanup != null) { n.Cleanup(); n.Cleanup = null; n.Subject = null; }
                return Maintain(n, leader.transform.position - leader.transform.forward * index * n.Arg<float>(4), 1, 2);
            }, ("leader", typeof(GameObject)), SpeedArgument, ArrivalArgument, ("index", typeof(int)), ("spacing", typeof(float)));
            Add(MovementPrefix + "Flock", null, Flock, ("neighbors", typeof(List<GameObject>)), SpeedArgument, ArrivalArgument, ("radius", typeof(float)), ("alignment", typeof(float)), ("cohesion", typeof(float)), ("separation", typeof(float)));
        }

        private static GameObject See(CoreTaskNode n, int list, int range, int angle, int mask, int offset)
        {
            var candidates = n.Arg<List<GameObject>>(list);
            if (candidates.Count == 0) candidates = n.Relay.Tactics.Enemies(n.Actor);
            var found = TacticalPerception.Nearest(n.Actor, candidates, candidate => !n.Relay.Tactics.SameTeam(n.Actor, candidate) && TacticalPerception.Visible(n.Actor, candidate, n.Arg<float>(range), n.Arg<float>(angle), n.Arg<int>(mask), n.Arg<Vector3>(offset)));
            if (found != null) n.Relay.Tactics.Remember(n.Actor, found, 10);
            return found;
        }
        private static Status Found(CoreTaskNode n, GameObject target)
        {
            // Clear old results on failure so stale targets cannot be accidentally reused.
            var stored = n.Store(target);
            return target != null ? stored : Status.Failure;
        }
        private static Status Navigate(CoreTaskNode n, Vector3 goal, int speed, int arrival) => TacticalMotion.Get(n).Navigate(goal, n.Arg<float>(speed), n.Arg<float>(arrival));
        private static Status Maintain(CoreTaskNode n, Vector3 goal, int speed, int arrival)
        {
            var status = Navigate(n, goal, speed, arrival);
            if (status != Status.Success) return status;
            n.Motion.Dispose(); n.Motion = null;
            return Status.Running;
        }

        private static Status Patrol(CoreTaskNode n)
        {
            var waypoints = n.Arg<List<GameObject>>(0);
            if (waypoints == null || waypoints.Count == 0 || waypoints.Count > 128 || waypoints.Any(point => point == null)) return Status.Failure;
            if (Time.time < n.Deadline) return Status.Running;
            if (n.Cursor >= waypoints.Count) n.Cursor = 0;
            var status = Navigate(n, waypoints[n.Cursor].transform.position, 1, 2);
            if (status != Status.Success) return status;
            n.Motion.Dispose(); n.Motion = null;
            n.Cursor = n.Arg<bool>(4) && waypoints.Count > 1 ? (n.Cursor + UnityEngine.Random.Range(1, waypoints.Count)) % waypoints.Count : (n.Cursor + 1) % waypoints.Count;
            n.Deadline = Time.time + Mathf.Clamp(n.Arg<float>(3), 0, 600);
            return Status.Running;
        }

        private static Status Wander(CoreTaskNode n, int speed, int arrival, int radius, int pause)
        {
            if (Time.time < n.Deadline) return Status.Running;
            if (!n.HasPoint)
            {
                var agent = n.Actor.GetComponent<NavMeshAgent>();
                if (agent == null || !agent.isOnNavMesh || n.Arg<float>(radius) <= 0 || n.Arg<float>(radius) > 1000) return Status.Failure;
                for (var i = 0; i < 12; i++)
                {
                    var offset = UnityEngine.Random.insideUnitCircle * n.Arg<float>(radius);
                    var candidate = n.Actor.transform.position + new Vector3(offset.x, 0, offset.y);
                    if (!NavMesh.SamplePosition(candidate, out var hit, 2, new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask })) continue;
                    n.Point = hit.position; n.HasPoint = true; break;
                }
                if (!n.HasPoint) return Status.Failure;
            }
            var status = Navigate(n, n.Point, speed, arrival);
            if (status == Status.Running) return status;
            n.Motion?.Dispose(); n.Motion = null; n.HasPoint = false;
            if (status == Status.Failure) return status;
            n.Deadline = Time.time + Mathf.Clamp(n.Arg<float>(pause), 0, 600);
            return Status.Running;
        }

        private static Status Flock(CoreTaskNode n)
        {
            var origin = n.Actor.transform.position;
            var alignment = Vector3.zero; var center = Vector3.zero; var separation = Vector3.zero; var count = 0;
            var neighbors = n.Arg<List<GameObject>>(0);
            if (neighbors == null || neighbors.Count > 128) return Status.Failure;
            if (neighbors.Count == 0) neighbors = n.Relay.Tactics.Teammates(n.Actor);
            foreach (var neighbor in neighbors)
            {
                if (!TacticalPerception.Living(neighbor) || neighbor == n.Actor) continue;
                var offset = origin - neighbor.transform.position;
                if (offset.magnitude > n.Arg<float>(3)) continue;
                var velocity = TacticalPerception.Predict(neighbor, 1) - neighbor.transform.position;
                alignment += velocity.sqrMagnitude > 0.01f ? velocity.normalized : neighbor.transform.forward;
                center += neighbor.transform.position;
                separation += offset / Mathf.Max(0.1f, offset.sqrMagnitude);
                count++;
            }
            if (count == 0) return Status.Failure;
            var direction = alignment.normalized * n.Arg<float>(4) + (center / count - origin).normalized * n.Arg<float>(5) + separation.normalized * n.Arg<float>(6);
            if (direction.sqrMagnitude < 0.0001f) { n.Motion?.Dispose(); n.Motion = null; return Status.Running; }
            return Maintain(n, origin + direction.normalized * Mathf.Max(2, n.Arg<float>(2) * 2), 1, 2);
        }
    }
}
