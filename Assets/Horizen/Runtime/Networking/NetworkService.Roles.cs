using System;
using System.Collections.Generic;
using Horizen.Lifetimes;
using MoonSharp.Interpreter;
using Unity.Netcode;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        internal event Action<ResourceScope, string, DynValue> RoleLifecycle;
        private readonly Queue<(string Name, DynValue Value, ResourceScope Scope)> roleEvents = new Queue<(string, DynValue, ResourceScope)>();
        private bool serverRole, clientRole, serverRoleDelivered, clientRoleDelivered;
        private int lastNetworkTick = int.MinValue;
        private ResourceScope serverRoleScope, clientRoleScope;

        private void QueueRoleStart()
        {
            lastNetworkTick = int.MinValue;
            serverRole = manager.IsServer; clientRole = manager.IsClient;
            if (serverRole)
            {
                serverRoleScope = wireScope.CreateChild("server-role");
                QueueRole("onServerStarted", RoleContext("server"), serverRoleScope);
            }
            if (clientRole)
            {
                clientRoleScope = wireScope.CreateChild("client-role");
                QueueRole("onClientStarted", RoleContext("client"), clientRoleScope);
            }
            if (serverRole)
            {
                foreach (var id in manager.ConnectedClientsIds) if (AdmissionVisiblePeer(id)) QueueRole("onClientConnected", Id(id), serverRoleScope);
            }
            else if (clientRole) QueueRole("onClientConnected", Id(manager.LocalClientId), clientRoleScope);
        }
        private DynValue RoleContext(string roleName)
        {
            var table = new Table(script);
            table.Set("role", DynValue.NewString(roleName));
            table.Set("host", DynValue.NewBoolean(manager != null && manager.IsHost));
            table.Set("localClientId", manager == null ? DynValue.Nil : Id(manager.LocalClientId));
            return DynValue.NewTable(table);
        }
        private void QueueRoleStop()
        {
            // Stops occur outside the disposed role scope. Never invoke a Lua callback from native callbacks or a Lua API call.
            if (clientRoleDelivered) QueueRole("onClientStopped", RoleContext("client"), root);
            if (serverRoleDelivered) QueueRole("onServerStopped", RoleContext("server"), root);
            serverRole = clientRole = serverRoleDelivered = clientRoleDelivered = false;
            serverRoleScope = clientRoleScope = null;
            lastNetworkTick = int.MinValue;
        }
        private void QueueRole(string name, DynValue value, ResourceScope scope)
        {
            if (roleEvents.Count >= 512) { WarnWire("Role lifecycle queue capacity exceeded."); return; }
            roleEvents.Enqueue((name, value, scope));
        }
        internal void FlushRoleLifecycle()
        {
            var count = roleEvents.Count;
            for (var i = 0; i < count; i++)
            {
                var item = roleEvents.Dequeue();
                if (item.Scope.IsDisposed) continue;
                if (item.Name == "onServerStarted") serverRoleDelivered = true;
                if (item.Name == "onClientStarted") clientRoleDelivered = true;
                RoleLifecycle?.Invoke(item.Scope, item.Name, item.Value);
            }
        }
        private void PollRoleTick()
        {
            if (wireScope == null || !wireReady || manager == null || !manager.IsListening) return;
            var tick = manager.ServerTime.Tick;
            if (lastNetworkTick == tick) return;
            lastNetworkTick = tick;
            var table = new Table(script); table.Set("tick", DynValue.NewNumber(tick)); table.Set("time", DynValue.NewNumber(manager.ServerTime.Time));
            table.Set("server", DynValue.NewBoolean(serverRole)); table.Set("client", DynValue.NewBoolean(clientRole));
            var payload = DynValue.NewTable(table);
            RoleLifecycle?.Invoke(wireScope, "onNetworkTick", payload);
        }
        /// <summary>Closes role resources before the game entry point is released.</summary>
        internal void EndRoleLifecycle()
        {
            try { StopWire(); }
            finally { FlushRoleLifecycle(); }
        }
    }
}
