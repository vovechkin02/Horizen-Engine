using MoonSharp.Interpreter;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Networking.Characters;
using Opsive.Shared.Networking;
using Unity.Netcode;
using UnityEngine;

namespace Horizen.Networking
{
    /// <summary>Separates native network identity from local entity ownership.</summary>
    internal static class NetworkAuthority
    {
        internal static NetworkObject Find(GameObject value) => value == null ? null : value.GetComponentInParent<NetworkObject>(true);

        internal static bool IsNetworked(GameObject value) => value != null &&
            (Find(value) != null || value.GetComponentInParent<INetworkInfo>(true) != null);

        internal static bool IsRecipeSimulation(GameObject value) => value != null &&
            value.GetComponentInParent<RecipeSimulationBoundary>(true) != null;

        internal static void RequireOffline(GameObject value)
        {
            RequireNativeOffline(value);
            if (IsRecipeSimulation(value)) throw new ScriptRuntimeException("Direct local mutations are disabled on server recipe simulations. Use Network.Characters with the carrier handle.");
        }

        // Native construction and validated server commands distinguish local simulation from network identity.
        internal static void RequireNativeOffline(GameObject value)
        {
            if (IsNetworked(value)) throw new ScriptRuntimeException("Direct local mutations are disabled on network objects. Use Network.Characters for supported server-owned commands or the Network lifecycle API.");
        }

        internal static void RequireLocalHierarchy(GameObject value)
        {
            RequireOffline(value);
            if (value != null && value.GetComponentInChildren<RecipeSimulationBoundary>(true) != null)
                throw new ScriptRuntimeException("A server recipe simulation cannot be managed by the local entity lifecycle.");
            RequireNativeLocalHierarchy(value);
        }

        internal static void RequireNativeLocalHierarchy(GameObject value)
        {
            RequireNativeOffline(value);
            if (value != null && (value.GetComponentInChildren<NetworkObject>(true) != null ||
                value.GetComponentInChildren<INetworkInfo>(true) != null))
                throw new ScriptRuntimeException("A network object cannot be managed by the local entity lifecycle.");
        }

        /// <summary>Common entry guard for generic and cached script-facing entity mutations.</summary>
        internal static void RequireScriptMutation(EntityRecord record)
        {
            if (!record.Alive) throw new ScriptRuntimeException("Entity is no longer alive.");
            ExecutionPolicy.RequireMutation(record.Scope);
            RequireLocalHierarchy(record.Object);
        }

        internal static bool SessionActive => NetworkService.CloudReserved || NetworkManager.Singleton != null &&
            (NetworkManager.Singleton.IsListening || NetworkManager.Singleton.ShutdownInProgress);
    }
}
