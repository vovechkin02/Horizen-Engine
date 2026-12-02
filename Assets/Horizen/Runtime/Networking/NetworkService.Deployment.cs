using System;
using System.Linq;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Networking.Characters;
using Horizen.Networking.Scripting;
using MoonSharp.Interpreter;
using Unity.Netcode;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        private bool recipeDirect;
        private bool requireSignedAdmission;
        private readonly Dictionary<ulong, double> directDeadlines = new Dictionary<ulong, double>();

        /// <summary>Applies the immutable game-manifest deployment policy before registering Lua APIs.</summary>
        internal void ConfigureDeployment(GameManifest.DeploymentSettings settings)
        {
            recipeDirect = settings?.networkPolicy == "recipeDirect";
            requireSignedAdmission = settings?.requireSignedAdmission == true;
        }

        private void RegisterDeployment(Table network)
        {
            Bind(network, "requiresSignedAdmission", 0, 0, a => DynValue.NewBoolean(requireSignedAdmission));
            Bind(network, "getDeploymentPolicy", 0, 0, a => DynValue.NewString(recipeDirect ? "recipeDirect" : "development"));
        }

        private void PollDirectAdmission()
        {
            if ((!recipeDirect && signedAdmission == null) || manager == null || !manager.IsServer || !manager.IsListening || manager.ShutdownInProgress) return;
            foreach (var peer in directDeadlines.Keys.ToArray())
            {
                if (readyPeers.Contains(peer)) { directDeadlines.Remove(peer); continue; }
                if (scheduler.RealTime < directDeadlines[peer]) continue;
                directDeadlines.Remove(peer);
                admitted.Remove(peer);
                identities.Remove(peer);
                DropWirePeer(peer);
                if (manager.ConnectedClientsIds.Contains(peer)) manager.DisconnectClient(peer);
            }
        }

        private void CheckCloudDeployment()
        {
            if (recipeDirect) throw new InvalidOperationException("Recipe-direct deployment requires named admission before native synchronization. MPS transport is not enabled by this policy.");
        }

        /// <summary>Rejects vendor network behaviours rather than relying on Lua authorization to intercept their native ingress.</summary>
        private void CheckDeploymentPrefab(GameObject prefab)
        {
            if (recipeDirect) NetworkRecipeProxy.ValidatePrefab(prefab);
        }

        private void CheckDirectDeployment(string mode, Table options)
        {
            if (!recipeDirect) return;
            if (!ownedManager || !manager.NetworkConfig.ForceSamePrefabs || manager.NetworkConfig.EnableSceneManagement || manager.NetworkConfig.PlayerPrefab != null || networkScenes.Count != 0)
                throw new InvalidOperationException("Recipe-direct deployment requires a Horizen-owned manager, no automatic player, and no synchronized scenes.");
            if (UnityEngine.Object.FindObjectsByType<NetworkObject>(FindObjectsInactive.Include).Length != 0 ||
                UnityEngine.Object.FindObjectsByType<GreedyVox.NetCode.NetCodeManager>(FindObjectsInactive.Include).Length != 0)
                throw new InvalidOperationException("Recipe-direct deployment does not allow pre-existing native network objects or vendor managers.");
            foreach (var prefab in prefabs.Values) CheckDeploymentPrefab(prefab);
            if (requireSignedAdmission && mode == "host")
                throw new InvalidOperationException("Signed-only deployment requires a dedicated server role, not a local host.");
            if (mode == "client")
            {
                if (options == null || options.Get("ticket").IsNil()) throw new InvalidOperationException("A named admission ticket is required.");
                if (requireSignedAdmission && !SignedAdmissionTickets.IsTransportToken(String(options.Get("ticket"))))
                    throw new InvalidOperationException("Signed-only deployment requires an externally issued credential.");
            }
            else if (requireSignedAdmission && signedAdmission == null)
                throw new InvalidOperationException("Configure a fresh external issuer before starting a signed-only server.");
            else if (!admissionEnabled || tickets.Count != 0 || cloudGateEnabled)
                throw new InvalidOperationException("Configure named-only admission before starting a recipe-direct server.");
        }
    }
}
