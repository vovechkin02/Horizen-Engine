using System;
using System.Collections;
using Horizen.Lifetimes;
using Unity.Netcode;
using UnityEngine;

namespace Horizen.Networking
{
    /// <summary>Holds prefab leases beyond VM disposal until the native NGO shutdown completes.</summary>
    public sealed class NetworkShutdownCleanup : MonoBehaviour
    {
        private NetworkManager manager;
        private GameObject[] prefabs;
        private ResourceScope scope;
        private bool destroyManager;
        private Action onStopped;
        private object reservation;

        internal void Begin(NetworkManager manager, GameObject[] prefabs, ResourceScope scope, bool destroyManager, Action onStopped, object reservation)
        {
            this.manager = manager;
            this.prefabs = prefabs;
            this.scope = scope;
            this.destroyManager = destroyManager;
            this.onStopped = onStopped;
            this.reservation = reservation;
            StartCoroutine(WaitForShutdown());
        }

        private IEnumerator WaitForShutdown()
        {
            while (manager != null && (manager.IsListening || manager.ShutdownInProgress)) yield return null;
            Release();
            Destroy(gameObject);
        }

        private void OnDestroy() => Release();

        private void Release()
        {
            var leases = scope;
            if (leases == null) return;
            scope = null;
            if (manager != null && (manager.IsListening || manager.ShutdownInProgress))
            {
                NativeNetworkReservation.Quarantine(reservation, leases);
                Debug.LogWarning("Horizen native cleanup host disappeared before NGO shutdown; retaining prefab leases until Play Mode restarts.");
                return;
            }
            var unregistered = true;
            if (manager != null)
            {
                try { onStopped?.Invoke(); }
                catch (Exception exception) { Debug.LogException(exception); }
                foreach (var prefab in prefabs)
                {
                    if (prefab == null) continue;
                    try { manager.RemoveNetworkPrefab(prefab); }
                    catch (Exception exception) { Debug.LogException(exception); unregistered = false; }
                }
            }
            if (!unregistered)
            {
                NativeNetworkReservation.Quarantine(reservation, leases);
                return;
            }
            try { leases.Dispose(); }
            catch (Exception exception) { Debug.LogException(exception); }
            finally
            {
                if (destroyManager && manager != null) Destroy(manager.gameObject);
                NativeNetworkReservation.Release(reservation, destroyManager ? manager : null);
            }
        }
    }
}
