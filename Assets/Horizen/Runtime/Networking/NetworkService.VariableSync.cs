using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Unity.Netcode;
using Kind = Horizen.Networking.Scripting.NetworkWireCodec.Kind;
using Packet = Horizen.Networking.Scripting.NetworkWireCodec.Packet;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        private readonly Dictionary<ulong, double> variableSyncRate = new Dictionary<ulong, double>();
        private VariableSync variableSync;
        private ulong nextSync;
        private double nextSyncRequest;

        /// <summary>Requests an atomic replacement of the visible client variable cache.</summary>
        private DynValue RequestVariableSync()
        {
            RequireWire(NetworkManager.ServerClientId, "server");
            if (manager.IsServer) throw new InvalidOperationException("Server variables are already authoritative.");
            if (variableSync != null || scheduler.RealTime < nextSyncRequest) throw new InvalidOperationException("Variable sync pending or rate limited.");
            nextSyncRequest = scheduler.RealTime + 3;
            var request = new VariableSync { Id = checked(++nextSync), Deadline = scheduler.RealTime + 15 };
            variableSync = request;
            try
            {
                request.Operation = scheduler.CreateOperation(wireScope, op =>
                {
                    if (scheduler.RealTime >= request.Deadline) throw new TimeoutException("Variable synchronization timed out; retry.");
                }, () => { if (variableSync == request) variableSync = null; });
                Send(NetworkManager.ServerClientId, Kind.VariableSyncRequest, request.Id, "", DynValue.Nil);
                return scheduler.Token(request.Operation);
            }
            catch { request.Operation?.Dispose(); variableSync = null; throw; }
        }

        private void ReceiveVariableSync(ulong sender, Packet packet)
        {
            if (packet.Id == 0) return;
            if (packet.Type == Kind.VariableSyncRequest)
            {
                if (!manager.IsServer || sender == NetworkManager.ServerClientId || !PeerReady(sender) || packet.Name != "" || !packet.Value.IsNil()) return;
                if (variableSyncRate.TryGetValue(sender, out var next) && scheduler.RealTime < next) return;
                variableSyncRate[sender] = scheduler.RealTime + 2;
                var entries = variables.Where(x => Visible(x.Value, sender) && VariableObjectVisible(x.Value, sender)).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => VariableBytes(x.Key, x.Value, Kind.VariableSyncEntry, packet.Id)).ToArray();
                Send(sender, Kind.VariableSyncBegin, packet.Id, "", DynValue.NewNumber(entries.Length));
                foreach (var bytes in entries) SendBytes(sender, bytes);
                Send(sender, Kind.VariableSyncEnd, packet.Id, "", DynValue.NewNumber(entries.Length));
                return;
            }
            var request = variableSync;
            if (manager.IsServer || sender != NetworkManager.ServerClientId || request == null || request.Id != packet.Id) return;
            try
            {
                if (packet.Type == Kind.VariableSyncBegin)
                {
                    if (request.Expected >= 0 || packet.Name != "") throw new ArgumentException("Duplicate synchronization start.");
                    request.Expected = Gameplay.StageNineValues.Integer(packet.Value, 0, 64);
                    return;
                }
                if (request.Expected < 0) throw new ArgumentException("Missing synchronization start.");
                if (packet.Type == Kind.VariableSyncEntry)
                {
                    if (request.Values.Count >= request.Expected || request.Values.ContainsKey(packet.Name)) throw new ArgumentException("Invalid synchronization entry.");
                    request.Values.Add(packet.Name, DecodeVariable(packet));
                    return;
                }
                if (packet.Type != Kind.VariableSyncEnd || packet.Name != "" || Gameplay.StageNineValues.Integer(packet.Value, 0, 64) != request.Expected || request.Values.Count != request.Expected) throw new ArgumentException("Incomplete variable synchronization.");
                var removed = variables.Where(x => !request.Values.ContainsKey(x.Key)).ToArray();
                variables.Clear();
                foreach (var pair in request.Values) variables.Add(pair.Key, pair.Value);
                foreach (var pair in removed) VariableEvent(pair.Key, pair.Value, true);
                foreach (var pair in request.Values) VariableEvent(pair.Key, pair.Value, false);
                request.Operation.Complete(DynValue.NewNumber(request.Values.Count));
                Emit("network.variablesResynced", DynValue.NewNumber(request.Values.Count));
            }
            catch (Exception exception) { request.Operation.Fail(exception); }
        }

        private void StopVariableSync()
        {
            variableSync?.Operation.Dispose();
            variableSync = null;
            variableSyncRate.Clear();
            nextSync = 0;
            nextSyncRequest = 0;
        }

        private sealed class VariableSync
        {
            internal ulong Id;
            internal double Deadline;
            internal int Expected = -1;
            internal LuaOperation Operation;
            internal readonly Dictionary<string, Variable> Values = new Dictionary<string, Variable>(StringComparer.Ordinal);
        }
    }
}
