using System;
using System.Linq;
using GreedyVox.NetCode;
using GreedyVox.NetCode.Character;
using GreedyVox.NetCode.Traits;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Inventory;
using Opsive.UltimateCharacterController.Traits;
using Unity.Netcode;
using UnityEngine;

namespace Horizen.Networking
{
    /// <summary>Validates the authored NGO/UCC component contract without changing NetworkBehaviour order.</summary>
    public static class NetworkPrefabValidation
    {
        public static void Validate(GameObject prefab)
        {
            if (prefab == null || prefab.scene.IsValid() || !prefab.activeSelf || prefab.GetComponent<NetworkObject>() == null ||
                prefab.GetComponentsInChildren<NetworkObject>(true).Length != 1)
                throw new ArgumentException("Expected an active prefab asset with one root NetworkObject.");
            if (prefab.GetComponentsInChildren<Component>(true).Any(c => c == null || IsPhoton(c.GetType().FullName)))
                throw new ArgumentException("Network prefab contains missing scripts or Photon components.");
            if (prefab.GetComponentsInChildren<Characters.NetworkRecipeProxy>(true).Length != 0) Characters.NetworkRecipeProxy.ValidatePrefab(prefab);
            var replication = prefab.GetComponentsInChildren<Characters.CharacterReplication>(true);
            if (replication.Length > 1 || (replication.Length == 1 && replication[0].gameObject != prefab))
                throw new ArgumentException("CharacterReplication must be authored once on the network root.");
            if (prefab.GetComponent<UltimateCharacterLocomotion>() == null)
            {
                if (replication.Length != 0) throw new ArgumentException("CharacterReplication requires native UCC locomotion.");
                return;
            }
#if !ULTIMATE_CHARACTER_CONTROLLER_MULTIPLAYER
            throw new InvalidOperationException("Enable UCC multiplayer support before using network characters.");
#else
            if (prefab.GetComponentInChildren<AnimatorMonitor>(true) == null) throw new ArgumentException("Network character requires a native AnimatorMonitor.");
            Require<NetCodeInfo>(prefab);
            Require<NetCodeCharacter>(prefab);
            Require<NetCodeCharacterTransformMonitor>(prefab);
            Require<NetCodeCharacterAnimatorMonitor>(prefab);
            Require<NetCodeLookSource>(prefab);
            Require<NetCodeEvent>(prefab);
            if (prefab.GetComponent<Health>() != null) Require<NetCodeHealthMonitor>(prefab);
            if (prefab.GetComponent<AttributeManager>() != null) Require<NetCodeAttributeMonitor>(prefab);
            if (prefab.GetComponent<Respawner>() != null) Require<NetCodeRespawnerMonitor>(prefab);
#endif
        }

        public static bool IsPhoton(string name) => name != null && (name.StartsWith("Photon.", StringComparison.Ordinal) ||
            name.StartsWith("ExitGames.Client.Photon.", StringComparison.Ordinal) || name.Contains(".PhotonPUN."));

        private static void Require<T>(GameObject prefab) where T : Component
        {
            if (prefab.GetComponent<T>() == null) throw new ArgumentException("Missing required NGO component: " + typeof(T).Name);
        }
    }
}
