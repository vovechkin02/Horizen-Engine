using System;
using System.Collections.Generic;
using Horizen.Networking;
using Horizen.Characters;
using Horizen.Lifetimes;
using Horizen.Gameplay.Behaviors.Lua;
using MoonSharp.Interpreter;
using Unity.Behavior;
using NativeEvents = Opsive.Shared.Events.EventHandler;
using UnityEngine;

namespace Horizen.Gameplay.Behaviors.Tasks
{
    /// <summary>Per-agent bounded signal inbox and resource guard counters, without Lua callbacks in physics messages.</summary>
    [DisallowMultipleComponent]
    public sealed class BehaviorSignalRelay : MonoBehaviour
    {
        private const int Capacity = 128;
        private readonly List<(string Name, string Payload)> signals = new List<(string, string)>();
        private readonly List<(string Name, GameObject Other)> contacts = new List<(string, GameObject)>();
        private readonly Dictionary<string, int> guards = new Dictionary<string, int>(StringComparer.Ordinal);
        internal bool Live;
        internal bool ServerMode;
        internal Func<bool> Authority;
        internal Func<bool> CleanupAuthority;
        internal bool CanCleanUp => ServerMode ? CleanupAuthority?.Invoke() == true : !NetworkAuthority.IsNetworked(gameObject) && !NetworkAuthority.IsRecipeSimulation(gameObject);
        internal LuaBehaviorRegistry LuaRegistry;
        internal BehaviorTaskServices TaskServices;
        internal Horizen.Gameplay.Behaviors.Tactics.TacticalMatch Tactics;
        internal Func<CoreTaskNode, string, Unity.Behavior.Node.Status> TreeCommand;
        private readonly Dictionary<string, bool?> interruptions = new Dictionary<string, bool?>(StringComparer.Ordinal);
        internal bool RegisterInterrupt(string key)
        {
            if (!CanExecute || string.IsNullOrWhiteSpace(key) || key.Length > 96 || interruptions.Count >= Capacity || interruptions.ContainsKey(key)) return false;
            interruptions.Add(key, null);
            return true;
        }
        internal void UnregisterInterrupt(string key) => interruptions.Remove(key);
        internal bool Interrupt(string key, bool success)
        {
            if (!CanExecute || !interruptions.ContainsKey(key)) return false;
            interruptions[key] = success;
            return true;
        }
        internal bool? ReadInterrupt(string key) => interruptions.TryGetValue(key, out var value) ? value : null;
        internal ResourceScope LuaScope;
        internal DynValue EntityHandle;
        internal BlackboardReference Blackboard;
        internal bool CanExecute => Live && (Authority?.Invoke() ?? false);
        internal static BehaviorSignalRelay Resolve(GameObject host) => host == null ? null : host.GetComponent<BehaviorExecutionHost>()?.Relay ?? host.GetComponent<BehaviorSignalRelay>();
        internal BlackboardVariable GetVariable(string name)
        {
            if (!CanExecute || Blackboard == null || !Blackboard.GetVariable(name, out BlackboardVariable variable)) throw new InvalidOperationException("Unknown or unavailable blackboard variable: " + name);
            return variable;
        }
        internal CharacterService Characters;
        internal TacticalMotion Motion;
        internal CoreTaskNode CombatOwner;
        private static readonly Dictionary<GameObject, BehaviorSignalRelay> coverOwners = new Dictionary<GameObject, BehaviorSignalRelay>();
        internal GameObject CoverPoint { get; private set; }

        internal bool CanReserveCover(GameObject point)
        {
            if (!Live || point == null || Tactics != null && !Tactics.CoverAvailable(gameObject, point.transform.position, 1)) return false;
            if (!coverOwners.TryGetValue(point, out var owner)) return true;
            if (owner != null && owner.Live && owner.CoverPoint == point) return owner == this;
            coverOwners.Remove(point);
            return true;
        }

        internal bool ReserveCover(GameObject point)
        {
            if (!CanReserveCover(point)) return false;
            if (CoverPoint == point) return true;
            ReleaseCover();
            if (Tactics != null && !Tactics.ReserveCover(gameObject, point.transform.position, 1)) return false;
            CoverPoint = point;
            coverOwners[point] = this;
            return true;
        }

        internal void ReleaseCover()
        {
            var point = CoverPoint;
            CoverPoint = null;
            Tactics?.ReleaseCover(gameObject);
            if (!ReferenceEquals(point, null) && coverOwners.TryGetValue(point, out var owner) && owner == this) coverOwners.Remove(point);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCoverReservations() => coverOwners.Clear();
        private bool damageSubscribed;
        private bool damaged;
        internal void Initialize(CharacterService characters)
        {
            Characters = characters;
            NativeEvents.RegisterEvent<float, Vector3, Vector3, GameObject, Collider>(gameObject, "OnHealthDamage", OnDamage);
            damageSubscribed = true;
        }
        private void OnDamage(float amount, Vector3 position, Vector3 force, GameObject attacker, Collider collider)
        {
            if (CanExecute && amount > 0) damaged = true;
        }
        internal bool ConsumeDamage()
        {
            var result = damaged;
            damaged = false;
            return result;
        }
        private void OnDestroy()
        {
            Clear();
            if (damageSubscribed) NativeEvents.UnregisterEvent<float, Vector3, Vector3, GameObject, Collider>(gameObject, "OnHealthDamage", OnDamage);
            Characters = null;
        }

        internal bool Send(string name, string payload)
        {
            if (!CanExecute || signals.Count >= Capacity || string.IsNullOrWhiteSpace(name) || name.Length > 512 || payload.Length > 4096) return false;
            signals.Add((name, payload));
            return true;
        }

        internal bool Receive(string name, out string payload)
        {
            payload = string.Empty;
            if (!Live) return false;
            for (var i = 0; i < signals.Count; i++)
            {
                if (signals[i].Name != name) continue;
                payload = signals[i].Payload;
                signals.RemoveAt(i);
                return true;
            }
            return false;
        }

        internal bool Contact(string name, string tag, out GameObject other)
        {
            other = null;
            if (!Live) return false;
            for (var i = 0; i < contacts.Count; i++)
            {
                var candidate = contacts[i];
                if (candidate.Other == null) { contacts.RemoveAt(i--); continue; }
                if (candidate.Name != name || (!string.IsNullOrEmpty(tag) && !candidate.Other.CompareTag(tag))) continue;
                other = candidate.Other;
                contacts.RemoveAt(i);
                return true;
            }
            return false;
        }

        internal bool Acquire(string key, int maximum)
        {
            if (!Live || maximum < 1 || maximum > 256 || string.IsNullOrWhiteSpace(key) || key.Length > 512) return false;
            guards.TryGetValue(key, out var count);
            if (count >= maximum || (!guards.ContainsKey(key) && guards.Count >= Capacity)) return false;
            guards[key] = count + 1;
            return true;
        }

        internal void Release(string key)
        {
            if (!guards.TryGetValue(key, out var count)) return;
            if (count <= 1) guards.Remove(key);
            else guards[key] = count - 1;
        }

        internal void Clear()
        {
            Motion?.Dispose();
            ReleaseCover();
            var combat = CombatOwner;
            CombatOwner = null;
            if (combat != null)
            {
                var cleanup = combat.Cleanup;
                combat.Cleanup = null;
                try { cleanup?.Invoke(); }
                catch (Exception exception) { Debug.LogWarning("Horizen combat cleanup: " + exception.Message); }
            }
            damaged = false;
            signals.Clear();
            contacts.Clear();
            guards.Clear();
            interruptions.Clear();
        }

        private void Record(string name, GameObject other)
        {
            if (!CanExecute || other == null) return;
            if (contacts.Count >= Capacity) contacts.RemoveAt(0);
            contacts.Add((name, other));
        }

        private void OnCollisionEnter(Collision value) => Record("HasEnteredCollision", value.gameObject);
        private void OnCollisionExit(Collision value) => Record("HasExitedCollision", value.gameObject);
        private void OnTriggerEnter(Collider value) => Record("HasEnteredTrigger", value.gameObject);
        private void OnTriggerExit(Collider value) => Record("HasExitedTrigger", value.gameObject);
        private void OnCollisionEnter2D(Collision2D value) => Record("HasEnteredCollision2D", value.gameObject);
        private void OnCollisionExit2D(Collision2D value) => Record("HasExitedCollision2D", value.gameObject);
        private void OnTriggerEnter2D(Collider2D value) => Record("HasEnteredTrigger2D", value.gameObject);
        private void OnTriggerExit2D(Collider2D value) => Record("HasExitedTrigger2D", value.gameObject);
        private void OnControllerColliderHit(ControllerColliderHit value) => Record("HasColliderHit", value.gameObject);
        private void OnDisable() => Clear();
    }
}
