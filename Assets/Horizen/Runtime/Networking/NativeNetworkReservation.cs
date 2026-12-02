using System;
using Horizen.Lifetimes;
using Unity.Netcode;
using UnityEngine;

namespace Horizen.Networking
{
    /// <summary>Prevents a new VM from adopting a native manager still owned by an earlier VM or shutdown drain.</summary>
    internal static class NativeNetworkReservation
    {
        private static object owner;
        private static NetworkManager retiredManager;
        private static ResourceScope quarantinedScope;
        internal static void Acquire(object token)
        {
            if (owner != null && !ReferenceEquals(owner, token)) throw new InvalidOperationException("Another Horizen VM owns the native network manager or its shutdown drain.");
            if (retiredManager != null || quarantinedScope != null) throw new InvalidOperationException("Previous NGO manager teardown has not completed; retry after destruction or restart Play Mode.");
            owner = token;
        }
        internal static void Release(object token, NetworkManager destroying = null)
        {
            if (!ReferenceEquals(owner, token)) return;
            retiredManager = destroying;
            owner = null;
        }
        /// <summary>Fail closed if a cleanup host disappears while NGO still references registered prefabs.</summary>
        internal static void Quarantine(object token, ResourceScope scope)
        {
            if (ReferenceEquals(owner, token)) quarantinedScope = scope;
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            var old = quarantinedScope;
            owner = null;
            retiredManager = null;
            quarantinedScope = null;
            try { old?.Dispose(); }
            catch (Exception exception) { Debug.LogWarning("Horizen previous NGO cleanup: " + exception.Message); }
        }
    }
}
