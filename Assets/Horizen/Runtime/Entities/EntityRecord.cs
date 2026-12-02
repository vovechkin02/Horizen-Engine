using System.Collections.Generic;
using Horizen.Assets;
using Horizen.Lifetimes;
using MoonSharp.Interpreter;
using UnityEngine;
using Unity.Netcode;
using Horizen.Networking;

namespace Horizen.Entities
{
    /// <summary>Tracks an entity's native lifetime, script state and resource ownership.</summary>
    internal sealed class EntityRecord
    {
        internal readonly long Id;
        internal readonly GameObject Object;
        internal readonly ResourceScope Scope;
        internal readonly bool Owned;
        internal readonly EntityId NativeId;
        internal readonly Dictionary<EntityId, (Component Component, DynValue Handle)> ComponentHandles = new Dictionary<EntityId, (Component, DynValue)>();
        internal readonly List<LuaComponent> Scripts = new List<LuaComponent>();
        internal AssetLease Lease;
        internal ResourceScope.Registration Registration;
        internal ResourceScope.Registration SceneRegistration;
        internal DynValue Handle;
        internal EntityRelay Relay;
        internal bool PendingPublication;
        internal bool PendingDestroy;
        internal bool DestroyNative;
        private readonly NetworkObject networkObject;
        private readonly ulong networkId;
        internal readonly bool NetworkBound;

        internal EntityRecord(long id, GameObject gameObject, ResourceScope scope, bool owned)
        {
            Id = id;
            Object = gameObject;
            NativeId = gameObject.GetEntityId();
            Scope = scope;
            Owned = owned;
            networkObject = NetworkAuthority.Find(gameObject);
            NetworkBound = networkObject != null;
            if (NetworkBound) networkId = networkObject.NetworkObjectId;
        }

        internal bool Alive => !PendingDestroy && !Scope.IsDisposed && Object != null && (Lease == null || !Lease.IsReleased) && (!NetworkBound || (networkObject != null && networkObject.IsSpawned && networkObject.NetworkObjectId == networkId));
    }
}
