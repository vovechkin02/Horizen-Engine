using Unity.Netcode;
using UnityEngine;

namespace Horizen.Networking.Inventory
{
    /// <summary>Prefab-authored, server-written stack pickup state. No client-triggered collection RPC.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed class NetworkLoot : NetworkBehaviour
    {
        private NetworkVariable<uint> item = new NetworkVariable<uint>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private NetworkVariable<int> amount = new NetworkVariable<int>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public uint ItemId => item.Value;
        public int Amount => amount.Value;
        public bool Ready => IsSpawned && amount.Value > 0;

        internal void Set(uint id, int count)
        {
            if (!IsServer || !IsSpawned || count < 0 || count > 1000000) throw new System.InvalidOperationException("Server authority and a bounded stack are required.");
            item.Value = id;
            amount.Value = count;
        }
    }
}
