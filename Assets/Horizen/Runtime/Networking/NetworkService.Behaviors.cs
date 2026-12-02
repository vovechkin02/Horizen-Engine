using System;
using System.Linq;
using Horizen.Lifetimes;
using Opsive.UltimateCharacterController.Character;
using Unity.Netcode;
using UnityEngine;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        internal ResourceScope TacticalServerScope => !disposed && ownsSession && !cloudConnecting && manager != null && manager.IsServer && manager.IsListening && !manager.ShutdownInProgress && serverRoleScope != null && !serverRoleScope.IsDisposed ? serverRoleScope : null;

        // Possession must end native AI commands while the AI still owns its cleanup authority.
        internal Action<GameObject> BeforeControlAssigned;

        internal ResourceScope BehaviorScope(GameObject actor) => CanControlBehavior(actor) ? TacticalServerScope : null;

        /// <summary>Resolves an authoritative native actor through either its authored network root or its recipe carrier.</summary>
        internal NetworkObject ResolveBehaviorActor(GameObject actor)
        {
            if (TacticalServerScope == null || actor == null) return null;
            var obj = actor.GetComponent<NetworkObject>();
            if (obj != null)
                return obj.GetComponent<UltimateCharacterLocomotion>() != null && TryFind(obj.NetworkObjectId, out var current) && current == obj && CanWriteControlled(obj) ? obj : null;
            foreach (var simulation in recipeSimulations.Values)
            {
                if (simulation.Record.Entity.Object != actor || simulation.Proxy == null) continue;
                var carrier = simulation.Proxy.NetworkObject;
                if (TryGetRecipeSimulation(carrier, out var verified) && verified == simulation) return carrier;
            }
            return null;
        }

        internal bool CanControlBehavior(GameObject actor)
        {
            if (sceneChange != null || sceneFault || !CanCleanupBehavior(actor)) return false;
            var native = actor.GetComponent<UltimateCharacterLocomotion>();
            return native.isActiveAndEnabled && native.Alive;
        }

        internal bool CanCleanupBehavior(GameObject actor)
        {
            var obj = ResolveBehaviorActor(actor);
            if (obj == null || controlQuarantine.ContainsKey(obj) || controls.Values.Any(x => x.Object == obj) || obj.IsPlayerObject) return false;
            var native = actor.GetComponent<UltimateCharacterLocomotion>();
            return native != null && actor.GetComponent<UltimateCharacterLocomotionHandler>() == null;
        }
    }
}
