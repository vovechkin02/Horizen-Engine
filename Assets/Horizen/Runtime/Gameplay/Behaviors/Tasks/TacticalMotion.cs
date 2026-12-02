using System;
using Horizen.Characters;
using Horizen.Entities;
using Horizen.Networking;
using Horizen.Networking.Characters;
using Opsive.UltimateCharacterController.Character;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Status = Unity.Behavior.Node.Status;

namespace Horizen.Gameplay.Behaviors.Tasks
{
    /// <summary>Exclusive, node-owned motion command with bounded repathing and native cancellation.</summary>
    internal sealed class TacticalMotion : IDisposable
    {
        private readonly BehaviorSignalRelay relay;
        private readonly GameObject actor;
        private readonly CharacterService.Record character;
        private readonly UltimateCharacterLocomotion networkNative;
        private readonly NavMeshAgent agent;
        private bool disposed, requested, direct, settingsChanged;
        private float nextRepath;
        private Vector3 destination;
        private float oldSpeed, oldStopping;
        private bool oldStopped;

        internal TacticalMotion(CoreTaskNode node, bool navigation)
        {
            relay = node.Relay;
            actor = node.Actor;
            if (relay == null || !relay.CanExecute || relay.Motion != null || actor == null || actor.GetComponent<EntityRelay>()?.Owner == null)
                throw new InvalidOperationException("Behavior motion requires an exclusive live agent on a registered entity.");
            if (relay.ServerMode) networkNative = actor.GetComponent<UltimateCharacterLocomotion>();
            else NetworkAuthority.RequireLocalHierarchy(actor);
            character = relay.ServerMode ? null : relay.Characters.FindNative(actor);
            if (character == null && networkNative == null && (actor.GetComponentInParent<UltimateCharacterLocomotion>(true) != null || actor.GetComponentInChildren<UltimateCharacterLocomotion>(true) != null))
                throw new InvalidOperationException("Register the UCC character before using movement tasks.");
            if (character != null)
            {
                character.Control.Check(true);
                if (character.Controller == "player") throw new InvalidOperationException("AI motion cannot control a player character.");
            }
            agent = actor.GetComponent<NavMeshAgent>();
            if (navigation && (agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh))
                throw new InvalidOperationException("A live agent on a baked NavMesh is required.");
            if (navigation && character != null) character.Control.Navigation();
            if (navigation && networkNative != null && networkNative.GetAbility<Opsive.UltimateCharacterController.Character.Abilities.AI.NavMeshAgentMovement>() == null)
                throw new InvalidOperationException("Authored network navigation ability is missing.");
            if (networkNative != null && (networkNative.GetAbility<Horizen.Characters.Control.ScriptMovementAbility>()?.IsActive == true || networkNative.GetAbility<Opsive.UltimateCharacterController.Character.Abilities.AI.NavMeshAgentMovement>()?.IsActive == true))
                throw new InvalidOperationException("Stop the existing NPC movement command first.");
            if (character != null && (character.Locomotion.GetAbility<Horizen.Characters.Control.ScriptMovementAbility>()?.IsActive == true || character.Locomotion.GetAbility<Opsive.UltimateCharacterController.Character.Abilities.AI.NavMeshAgentMovement>()?.IsActive == true))
                throw new InvalidOperationException("Stop the existing character movement command before running behavior motion.");
            if (navigation && (agent.hasPath || agent.pathPending)) throw new InvalidOperationException("Stop the existing navigation path first.");
            if (navigation && character == null && networkNative == null && (!agent.updatePosition || actor.GetComponent<Rigidbody>() != null || actor.GetComponent<CharacterController>() != null))
                throw new InvalidOperationException("Use a NavMesh-only entity or a registered UCC character.");
            direct = !navigation;
            if (navigation)
            {
                oldSpeed = agent.speed;
                oldStopping = agent.stoppingDistance;
                oldStopped = agent.isStopped;
            }
            relay.Motion = this;
        }

        internal static TacticalMotion Get(CoreTaskNode node, bool navigation = true)
        {
            return node.Motion ??= new TacticalMotion(node, navigation);
        }

        internal Status Navigate(Vector3 goal, float speed, float arrival)
        {
            if (disposed || actor == null || !actor.activeInHierarchy || agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh) return Status.Failure;
            Validate(speed, arrival);
            if (Vector3.Distance(actor.transform.position, goal) <= arrival) return Status.Success;
            if (!requested || Time.time >= nextRepath && (destination - goal).sqrMagnitude > 0.0625f)
            {
                if (!NavMesh.SamplePosition(goal, out var hit, Mathf.Max(1, arrival), new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask })) return Status.Failure;
                settingsChanged = true;
                agent.speed = speed;
                agent.stoppingDistance = arrival;
                agent.isStopped = false;
                // UCC moves through its authored NavMeshAgentMovement ability; no second transform simulation.
                requested = true;
                if (!(networkNative != null ? CharacterReplicationCommands.Navigate(networkNative, hit.position) : character != null ? character.Control.MoveTo(hit.position) : agent.SetDestination(hit.position))) return Status.Failure;
                destination = goal;
                nextRepath = Time.time + 0.2f;
            }
            if (agent.pathPending) return Status.Running;
            if (agent.pathStatus == NavMeshPathStatus.PathInvalid || agent.pathStatus == NavMeshPathStatus.PathPartial) return Status.Failure;
            if (Vector3.Distance(actor.transform.position, goal) <= arrival + 0.05f) return Status.Success;
            if (!agent.hasPath && agent.remainingDistance <= arrival) return Status.Failure;
            return Status.Running;
        }

        internal void ResetGoal()
        {
            requested = false;
        }

        internal Status MoveTowards(Vector3 goal, float speed, float arrival)
        {
            if (disposed || actor == null || !actor.activeInHierarchy) return Status.Failure;
            Validate(speed, arrival);
            var delta = goal - actor.transform.position;
            if (delta.magnitude <= arrival) return Status.Success;
            if (networkNative != null)
            {
                var direction = delta.normalized;
                requested = true;
                return CharacterReplicationCommands.Move(networkNative, new Vector2(direction.x, direction.z) * Mathf.Clamp01(speed), true) ? Status.Running : Status.Failure;
            }
            if (character != null)
            {
                var direction = delta.normalized;
                requested = true;
                return character.Control.Move(new Vector2(direction.x, direction.z) * Mathf.Clamp01(speed), true) ? Status.Running : Status.Failure;
            }
            if (actor.GetComponent<Rigidbody>() != null || actor.GetComponent<Rigidbody2D>() != null || actor.GetComponent<CharacterController>() != null || agent != null)
                return Status.Failure;
            actor.transform.position = Vector3.MoveTowards(actor.transform.position, goal, speed * Time.deltaTime);
            return Status.Running;
        }

        internal Status Rotate(Vector3 direction, float degrees, float tolerance)
        {
            if (disposed || actor == null || !actor.activeInHierarchy) return Status.Failure;
            Validate(degrees, tolerance);
            if (direction.sqrMagnitude < 0.000001f) return Status.Success;
            if (networkNative != null)
            {
                direction = Vector3.ProjectOnPlane(direction, networkNative.Up);
                if (direction.sqrMagnitude < 0.000001f || Vector3.Angle(Vector3.ProjectOnPlane(actor.transform.forward, networkNative.Up), direction) <= tolerance) return Status.Success;
                requested = true;
                return CharacterReplicationCommands.Face(networkNative, direction.normalized, degrees) ? Status.Running : Status.Failure;
            }
            if (character != null)
            {
                direction = Vector3.ProjectOnPlane(direction, character.Locomotion.Up);
                if (direction.sqrMagnitude < 0.000001f) return Status.Success;
                if (Vector3.Angle(Vector3.ProjectOnPlane(actor.transform.forward, character.Locomotion.Up), direction) <= tolerance) return Status.Success;
                requested = true;
                return character.Control.Face(direction, degrees) ? Status.Running : Status.Failure;
            }
            if (actor.GetComponent<Rigidbody>() != null || actor.GetComponent<Rigidbody2D>() != null || actor.GetComponent<CharacterController>() != null || agent != null) return Status.Failure;
            var rotation = Quaternion.LookRotation(direction.normalized);
            actor.transform.rotation = Quaternion.RotateTowards(actor.transform.rotation, rotation, degrees * Time.deltaTime);
            return Quaternion.Angle(actor.transform.rotation, rotation) <= tolerance ? Status.Success : Status.Running;
        }

        private static void Validate(float speed, float arrival)
        {
            if (!(speed > 0 && speed <= 1000 && arrival >= 0.01f && arrival <= 1000)) throw new ArgumentException("Invalid movement speed or arrival tolerance.");
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try
            {
                if (actor == null || relay == null || !relay.CanCleanUp) return;
                if (requested && networkNative != null && networkNative.isActiveAndEnabled) CharacterReplicationCommands.Stop(networkNative);
                if (requested && character != null && character.Alive && character.Locomotion.isActiveAndEnabled) character.Control.Stop();
                if (!direct && settingsChanged && agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh)
                {
                    agent.ResetPath();
                    agent.speed = oldSpeed;
                    agent.stoppingDistance = oldStopping;
                    agent.isStopped = oldStopped;
                }
            }
            catch (Exception exception) { Debug.LogWarning("Horizen behavior motion cleanup: " + exception.Message); }
            finally { if (relay != null && relay.Motion == this) relay.Motion = null; }
        }
    }
}
