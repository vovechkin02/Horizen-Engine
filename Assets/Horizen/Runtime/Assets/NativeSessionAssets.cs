using System;
using System.Collections.Generic;
using Horizen.Lifetimes;
using UnityEngine;

namespace Horizen.Assets
{
    /// <summary>Retains dependencies which native vendor pools may reference after a game VM has ended.</summary>
    internal static class NativeSessionAssets
    {
        private static ResourceScope lifetime;
        private static readonly Dictionary<(string Address, string Type), AssetLease> retained = new Dictionary<(string, string), AssetLease>();
        internal static int Count => retained.Count;

        internal static void Retain(AssetLease lease)
        {
            ExecutionPolicy.RequireGlobalMutation("native pool dependency retention");
            var key = (lease.Address, lease.Type);
            if (retained.TryGetValue(key, out var existing))
            {
                if (!ReferenceEquals(existing.Value, lease.Value)) throw new InvalidOperationException("A native pool still owns a different asset identity; restart the Unity play session before changing its catalog.");
                return;
            }
            if (retained.Count >= 256) throw new InvalidOperationException("Native pool dependency capacity exceeded for this Unity play session.");
            lifetime ??= new ResourceScope("native-session-pool-assets");
            lease.TransferTo(lifetime);
            lease.RetainedForNativePool = true;
            retained.Add(key, lease);
        }

        /// <summary>Releases previous-play-session leases after Unity has torn down its native scene and pool objects.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            var old = lifetime;
            lifetime = null;
            retained.Clear();
            try { old?.Dispose(); }
            catch (Exception exception) { Debug.LogWarning("Horizen previous-session asset cleanup: " + exception.Message); }
        }
    }
}
