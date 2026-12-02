using System;
using System.Collections.Generic;
using System.Linq;
using MoonSharp.Interpreter;
using Unity.Netcode;
using Horizen.Networking.Scripting;
using static Horizen.Entities.LuaValues;
using Kind = Horizen.Networking.Scripting.NetworkWireCodec.Kind;
using Packet = Horizen.Networking.Scripting.NetworkWireCodec.Packet;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        private readonly Dictionary<string, Variable> variables = new Dictionary<string, Variable>(StringComparer.Ordinal);

        private void RegisterVariables(Table table)
        {
            Bind(table, "resync", 0, 0, a => RequestVariableSync());
            Bind(table, "create", 1, 1, a => CreateVariable(Table(a[0])));
            Bind(table, "get", 1, 1, a => variables.TryGetValue(Name(a[0]), out var variable) ? VariableValue(variable) : DynValue.Nil);
            Bind(table, "exists", 1, 1, a => DynValue.NewBoolean(variables.ContainsKey(Name(a[0]))));
            Bind(table, "getAll", 0, 0, a => List(variables.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => VariableSnapshot(x.Key, x.Value))));
            Bind(table, "set", 2, 2, a => { Horizen.Lifetimes.ExecutionPolicy.RequireServerGameplay("Network.Variables.set"); return SetBehaviorVariable(Name(a[0]), a[1]); });
            Bind(table, "onChanged", 2, 2, a => entities.Events.Subscribe("global:network.variableChanged." + Name(a[0]), a[1], scheduler.CurrentScope ?? root));
            Bind(table, "remove", 1, 1, a =>
            {
                Server(); RequireVariableSession(); return DynValue.NewBoolean(RemoveVariable(Name(a[0])));
            });
        }
        // Shared explicit server write path used by Lua variables and opt-in AI publication.
        internal DynValue SetBehaviorVariable(string name, DynValue input)
        {
            Server(); RequireVariableSession(); name = Name(DynValue.NewString(name));
            if (!variables.TryGetValue(name, out var variable)) throw new ArgumentException("Unknown variable.");
            var value = ConvertWire(variable.Type, input, true);
            var next = new Variable(variable.Type, variable.Read, variable.Owner, value);
            var packet = VariableBytes(name, next);
            next.Value = NetworkWireCodec.Copy(script, value);
            variables[name] = next;
            PublishVariable(name, next, packet, false);
            return VariableValue(next);
        }

        /// <summary>Publishes a compact public scoreboard through an explicitly provisioned replicated table.</summary>
        internal void PublishTacticalScoreboard(string name, DynValue input)
        {
            Server(); RequireVariableSession();
            name = Name(DynValue.NewString(name));
            if (!variables.TryGetValue(name, out var variable) || variable.Type != "table" || variable.Read != "everyone")
                throw new InvalidOperationException("Scoreboard requires an existing public server-written table variable.");
            SetBehaviorVariable(name, input);
        }

        private void RequireVariableSession()
        {
            if (wireScope == null || !wireReady) throw new InvalidOperationException("No ready Lua network session.");
        }
        private DynValue CreateVariable(Table options)
        {
            Server(); RequireVariableSession(); var name = Name(options.Get("name"));
            if (variables.Count >= 64 || variables.ContainsKey(name)) throw new ArgumentException("Duplicate or excessive network variables.");
            var type = TypeName(options.Get("type"));
            if (type == "nil" || type == "any") throw new ArgumentException("Variables require a concrete type.");
            var read = options.Get("readPermission").IsNil() ? "everyone" : String(options.Get("readPermission"));
            if (!options.Get("writePermission").IsNil() && String(options.Get("writePermission")) != "server") throw new ArgumentException("Only server-written variables are supported.");
            if (read != "everyone" && read != "owner" && read != "server") throw new ArgumentException("Invalid read permission.");
            var owner = read == "owner" ? ParseId(options.Get("owner")) : NetworkManager.ServerClientId;
            if (read == "owner") RequireClient(owner);
            var variable = new Variable(type, read, owner, ConvertWire(type, options.Get("value"), true));
            var bytes = VariableBytes(name, variable);
            variable.Value = NetworkWireCodec.Copy(script, variable.Value);
            variables.Add(name, variable);
            PublishVariable(name, variable, bytes, false);
            return VariableSnapshot(name, variable);
        }
        private DynValue VariableValue(Variable variable)
        {
            // Object variables may reference an object that has despawned or is not visible on this peer.
            if (variable.Type == "networkObject") return TryFind(ParseId(variable.Value), out var obj) ? Wrap(obj) : DynValue.Nil;
            return NetworkWireCodec.Copy(script, variable.Value);
        }
        private DynValue VariableSnapshot(string name, Variable variable, bool removed = false)
        {
            var table = new Table(script); table.Set("name", DynValue.NewString(name)); table.Set("type", DynValue.NewString(variable.Type));
            table.Set("readPermission", DynValue.NewString(variable.Read)); table.Set("writePermission", DynValue.NewString("server"));
            if (variable.Read == "owner") table.Set("owner", Id(variable.Owner));
            if (!removed) table.Set("value", VariableValue(variable)); return DynValue.NewTable(table);
        }
        private byte[] VariableBytes(string name, Variable variable, Kind kind = Kind.Variable, ulong id = 0)
        {
            var table = new Table(script); table.Set("type", DynValue.NewString(variable.Type)); table.Set("read", DynValue.NewString(variable.Read));
            table.Set("owner", Id(variable.Owner)); table.Set("value", variable.Value);
            var bytes = NetworkWireCodec.Encode(kind, id, name, DynValue.NewTable(table));
            if (bytes.Length > 2048) throw new ArgumentException("Replicated variable exceeds 2048 bytes.");
            return bytes;
        }
        private static bool Visible(Variable variable, ulong peer) => variable.Read == "everyone" || variable.Read == "owner" && variable.Owner == peer;
        private void PublishVariable(string name, Variable variable, byte[] bytes, bool removed)
        {
            foreach (var peer in readyPeers.ToArray())
                if (peer != NetworkManager.ServerClientId && IsPeer(peer) && Visible(variable, peer))
                {
                    try
                    {
                        if (!removed && !VariableObjectVisible(variable, peer)) Send(peer, Kind.RemoveVariable, 0, name, DynValue.Nil);
                        else SendBytes(peer, bytes);
                    }
                    catch (Exception) { WarnWire("Variable update could not be sent."); }
                }
            VariableEvent(name, variable, removed);
        }
        private bool RemoveVariable(string name)
        {
            if (!variables.TryGetValue(name, out var variable)) return false;
            variables.Remove(name);
            PublishVariable(name, variable, NetworkWireCodec.Encode(Kind.RemoveVariable, 0, name, DynValue.Nil), true);
            return true;
        }
        private void RemovePeerVariables(ulong peer)
        {
            if (manager == null || !manager.IsServer || peer == NetworkManager.ServerClientId) return;
            // Owner-only values are session-member scoped; a future client must not inherit them.
            foreach (var pair in variables.Where(x => x.Value.Read == "owner" && x.Value.Owner == peer).ToArray()) RemoveVariable(pair.Key);
        }
        private void SyncVariables(ulong peer)
        {
            foreach (var pair in variables.OrderBy(x => x.Key, StringComparer.Ordinal))
                if (Visible(pair.Value, peer) && VariableObjectVisible(pair.Value, peer)) SendBytes(peer, VariableBytes(pair.Key, pair.Value));
        }
        private bool VariableObjectVisible(Variable variable, ulong peer) => variable.Type != "networkObject" ||
            TryFind(ParseId(variable.Value), out var obj) && obj.IsNetworkVisibleTo(peer);
        private void ReceiveVariable(Packet packet)
        {
            var name = Name(DynValue.NewString(packet.Name));
            if (packet.Type == Kind.RemoveVariable)
            {
                if (!packet.Value.IsNil()) throw new ArgumentException("Invalid variable removal.");
                if (variables.TryGetValue(name, out var old)) { variables.Remove(name); VariableEvent(name, old, true); }
                return;
            }
            var variable = DecodeVariable(packet);
            if (variables.Count >= 64 && !variables.ContainsKey(name)) throw new ArgumentException("Too many variables.");
            if (variables.TryGetValue(name, out var previous) && (previous.Type != variable.Type || previous.Read != variable.Read || previous.Owner != variable.Owner)) throw new ArgumentException("Variable declaration changed without removal.");
            variables[name] = variable; VariableEvent(name, variable, false);
        }
        private Variable DecodeVariable(Packet packet)
        {
            var name = Name(DynValue.NewString(packet.Name));
            var data = Table(packet.Value); var type = TypeName(data.Get("type")); var read = String(data.Get("read")); var owner = ParseId(data.Get("owner"));
            if (type == "any" || type == "nil" || read != "everyone" && (read != "owner" || owner != manager.LocalClientId)) throw new ArgumentException("Invalid variable visibility.");
            var value = data.Get("value");
            if (type == "networkObject") ParseId(value); else value = ConvertWire(type, value, false);
            var variable = new Variable(type, read, owner, value);
            VariableBytes(name, variable); // Enforce the same bound on received values.
            return variable;
        }
        private void VariableEvent(string name, Variable variable, bool removed)
        {
            var value = VariableSnapshot(name, variable, removed);
            value.Table.Set("removed", DynValue.NewBoolean(removed));
            if (removed) value.Table.Set("value", DynValue.Nil);
            Emit("network.variableChanged", value);
            Emit("network.variableChanged." + name, VariableSnapshotForEvent(name, variable, removed));
        }
        private DynValue VariableSnapshotForEvent(string name, Variable variable, bool removed)
        {
            var value = VariableSnapshot(name, variable, removed);
            value.Table.Set("removed", DynValue.NewBoolean(removed));
            if (removed) value.Table.Set("value", DynValue.Nil);
            return value;
        }
        private sealed class Variable
        {
            internal readonly string Type, Read;
            internal readonly ulong Owner;
            internal DynValue Value;
            internal Variable(string type, string read, ulong owner, DynValue value) { Type = type; Read = read; Owner = owner; Value = value; }
        }
    }
}
