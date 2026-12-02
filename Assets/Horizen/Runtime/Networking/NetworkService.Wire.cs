using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Horizen.Lifetimes;
using Horizen.Networking.Scripting;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Unity.Collections;
using Unity.Netcode;
using static Horizen.Entities.LuaValues;
using Kind = Horizen.Networking.Scripting.NetworkWireCodec.Kind;
using Packet = Horizen.Networking.Scripting.NetworkWireCodec.Packet;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        private const string WireChannel = "horizen.lua.v1";
        private readonly Dictionary<string, Endpoint> rpcEndpoints = new Dictionary<string, Endpoint>(StringComparer.Ordinal);
        private readonly Dictionary<string, Endpoint> messageEndpoints = new Dictionary<string, Endpoint>(StringComparer.Ordinal);
        private readonly Dictionary<ulong, Request> requests = new Dictionary<ulong, Request>();
        private readonly List<Invocation> invocations = new List<Invocation>();
        private readonly Queue<(ulong Sender, byte[] Bytes)> inbox = new Queue<(ulong, byte[])>();
        private readonly Dictionary<ulong, PeerBudget> peerBudgets = new Dictionary<ulong, PeerBudget>();
        private readonly Dictionary<ulong, ulong> lastIncomingRequest = new Dictionary<ulong, ulong>();
        private readonly HashSet<ulong> readyPeers = new HashSet<ulong>();
        private CustomMessagingManager wireManager;
        private ResourceScope wireScope;
        private ulong nextRequest;
        private bool wireReady;
        private double nextHello;
        private bool wireWarning;
        private int inboxBytes;
        private readonly HashSet<string> wireTypes = new HashSet<string>(StringComparer.Ordinal)
        { "any", "nil", "boolean", "number", "integer", "string", "table", "vector3", "quaternion", "networkObject" };

        private void RegisterWire(Table network)
        {
            var rpc = new Table(script); var messages = new Table(script); var variables = new Table(script);
            network.Set("RPC", DynValue.NewTable(rpc)); network.Set("Messages", DynValue.NewTable(messages)); network.Set("Variables", DynValue.NewTable(variables));
            Bind(network, "getReadyClients", 0, 0, a => { Server(); return List(readyPeers.Where(PeerReady).OrderBy(id => id).Select(Id)); });
            Bind(network, "isReady", 0, 0, a => DynValue.NewBoolean(wireReady && wireScope != null));
            Bind(network, "awaitReady", 0, 1, a =>
            {
                Running(); var scope = wireScope ?? throw new InvalidOperationException("Script transport is not started.");
                var owner = scheduler.CurrentScope ?? scope;
                var deadline = scheduler.RealTime + (a.Count == 1 ? Timeout(a[0]) : 15);
                return scheduler.Token(scheduler.CreateOperation(owner, op =>
                {
                    if (wireScope != scope) throw new InvalidOperationException("Network session stopped.");
                    if (wireReady) op.Complete(DynValue.True);
                    else if (scheduler.RealTime >= deadline) throw new TimeoutException("Lua network protocol handshake timed out.");
                }));
            });
            Bind(rpc, "register", 2, 2, a => RegisterEndpoint(rpcEndpoints, Name(a[0]), Table(a[1]), true));
            Bind(rpc, "unregister", 1, 1, a => RemoveEndpoint(rpcEndpoints, Name(a[0])));
            Bind(rpc, "callServer", 2, 3, a => Call(NetworkManager.ServerClientId, Name(a[0]), a[1], a.Count == 3 ? Timeout(a[2]) : 10, "server"));
            Bind(rpc, "callClient", 3, 4, a => { Server(); return Call(ParseId(a[0]), Name(a[1]), a[2], a.Count == 4 ? Timeout(a[3]) : 10, "client"); });
            Bind(messages, "register", 2, 2, a => RegisterEndpoint(messageEndpoints, Name(a[0]), Table(a[1]), false));
            Bind(messages, "unregister", 1, 1, a => RemoveEndpoint(messageEndpoints, Name(a[0])));
            Bind(messages, "sendServer", 2, 2, a => { SendMessage(NetworkManager.ServerClientId, Name(a[0]), a[1], "server"); return DynValue.True; });
            Bind(messages, "sendClient", 3, 3, a => { Server(); SendMessage(ParseId(a[0]), Name(a[1]), a[2], "client"); return DynValue.True; });
            Bind(messages, "broadcast", 2, 2, a =>
            {
                Server(); RequireVariableSession(); var name = Name(a[0]); var data = PrepareEndpoint(messageEndpoints, name, a[1], "client");
                var bytes = NetworkWireCodec.Encode(Kind.Message, 0, name, data);
                var count = 0;
                foreach (var peer in manager.ConnectedClientsIds.ToArray()) if (PeerReady(peer) && ReferencesVisible(messageEndpoints[name], data, peer)) { SendBytes(peer, bytes); count++; }
                return DynValue.NewNumber(count);
            });
            RegisterVariables(variables);
        }

        private static string Name(DynValue value)
        {
            var name = String(value);
            if (name.Length > 96 || !Regex.IsMatch(name, @"\A[A-Za-z_][A-Za-z0-9_.-]*\z")) throw new ArgumentException("Invalid network name.");
            return name;
        }
        private static double Timeout(DynValue value)
        {
            var seconds = Number(value);
            if (seconds < 0.1 || seconds > 60) throw new ArgumentException("Timeout must be 0.1–60 seconds.");
            return seconds;
        }
        private string TypeName(DynValue value)
        {
            var type = String(value);
            if (!wireTypes.Contains(type)) throw new ArgumentException("Unknown wire type: " + type);
            return type;
        }

        private DynValue RegisterEndpoint(Dictionary<string, Endpoint> registry, string name, Table options, bool rpc)
        {
            if (registry.ContainsKey(name) || registry.Count >= 128) throw new ArgumentException("Duplicate or excessive network endpoints.");
            var direction = String(options.Get("direction"));
            if (direction != "server" && direction != "client") throw new ArgumentException("Endpoint direction must be server or client.");
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            var parameters = options.Get("parameters");
            if (!parameters.IsNil()) foreach (var pair in Table(parameters).Pairs)
            {
                if (fields.Count >= 32) throw new ArgumentException("Too many endpoint fields.");
                var type = TypeName(pair.Value);
                if (type == "nil" || type == "any") throw new ArgumentException("Parameter fields require a concrete type.");
                fields.Add(Name(pair.Key), type);
            }
            var handler = options.Get("handler");
            if (!handler.IsNil() && handler.Type != DataType.Function) throw new ArgumentException("Handler must be a Lua function.");
            var result = rpc && !options.Get("result").IsNil() ? TypeName(options.Get("result")) : "any";
            var permission = options.Get("permission").IsNil() ? "everyone" : String(options.Get("permission"));
            var ownerField = options.Get("ownerParameter").IsNil() ? null : Name(options.Get("ownerParameter"));
            if (permission != "everyone" && permission != "server" && permission != "owner") throw new ArgumentException("Invalid endpoint permission.");
            if (permission == "owner" && (direction != "server" || ownerField == null || !fields.TryGetValue(ownerField, out var ownerType) || ownerType != "networkObject"))
                throw new ArgumentException("Owner permission requires a server endpoint and a networkObject ownerParameter.");
            if (permission != "owner" && ownerField != null) throw new ArgumentException("ownerParameter requires owner permission.");
            var scope = scheduler.CurrentScope ?? root;
            var endpoint = new Endpoint(direction, fields, result, handler, scope, permission, ownerField);
            registry.Add(name, endpoint);
            endpoint.Registration = scope.Track(new WireCleanup(() => { if (registry.TryGetValue(name, out var current) && current == endpoint) registry.Remove(name); }));
            return DynValue.True;
        }
        private static DynValue RemoveEndpoint(Dictionary<string, Endpoint> registry, string name)
        {
            if (!registry.TryGetValue(name, out var endpoint)) return DynValue.False;
            registry.Remove(name); endpoint.Registration.Dispose(); endpoint.Removed = true; return DynValue.True;
        }

        // Transform only explicitly declared networkObject fields into native identity references.
        private DynValue ConvertWire(string type, DynValue value, bool outgoing)
        {
            switch (type)
            {
                case "any": return NetworkWireCodec.Copy(script, value);
                case "nil": if (value.IsNil() || value.Type == DataType.Void) return DynValue.Nil; break;
                case "boolean": if (value.Type == DataType.Boolean) return value; break;
                case "number": if (value.Type == DataType.Number && !double.IsNaN(value.Number) && !double.IsInfinity(value.Number)) return value; break;
                case "integer": if (value.Type == DataType.Number && Math.Abs(value.Number) <= 9007199254740991d && Math.Truncate(value.Number) == value.Number) return value; break;
                case "string": if (value.Type == DataType.String) return value; break;
                case "table": if (value.Type == DataType.Table) return NetworkWireCodec.Copy(script, value); break;
                case "vector3": return Vector(script, Vector(value));
                case "quaternion": return Rotation(script, Rotation(value));
                case "networkObject":
                    if (outgoing) return Id(Resolve(value).NetworkObjectId);
                    if (TryFind(ParseId(value), out var obj)) return Wrap(obj);
                    throw new ArgumentException("Network object is not visible or no longer spawned.");
            }
            throw new ArgumentException("Expected wire value of type " + type + ".");
        }
        private DynValue ConvertFields(Endpoint endpoint, DynValue payload, bool outgoing)
        {
            var source = Table(payload); var result = new Table(script);
            if (source.MetaTable != null) throw new ArgumentException("Parameter tables must not have metatables.");
            foreach (var pair in source.Pairs)
                if (pair.Key.Type != DataType.String || !endpoint.Fields.ContainsKey(pair.Key.String)) throw new ArgumentException("Unexpected network parameter.");
            foreach (var field in endpoint.Fields) result.Set(field.Key, ConvertWire(field.Value, source.Get(field.Key), outgoing));
            return DynValue.NewTable(result);
        }
        private Endpoint GetEndpoint(Dictionary<string, Endpoint> registry, string name, string direction)
        {
            if (!registry.TryGetValue(name, out var endpoint) || endpoint.Direction != direction || endpoint.Scope.IsDisposed || endpoint.Removed)
                throw new ArgumentException("Unknown or mismatched network endpoint.");
            return endpoint;
        }
        private DynValue PrepareEndpoint(Dictionary<string, Endpoint> registry, string name, DynValue payload, string direction) => ConvertFields(GetEndpoint(registry, name, direction), payload, true);

        private void RequireWire(ulong peer, string direction)
        {
            Running();
            if (wireScope == null || !wireReady) throw new InvalidOperationException("Await Network.awaitReady() before sending.");
            if (direction == "server" && (!manager.IsClient || peer != NetworkManager.ServerClientId)) throw new InvalidOperationException("Client role required.");
            if (direction == "client" && !manager.IsServer) throw new InvalidOperationException("Server role required.");
            if (!PeerReady(peer)) throw new InvalidOperationException("Peer has not completed the Lua protocol handshake.");
        }
        private bool PeerReady(ulong peer) => manager != null && (peer == manager.LocalClientId && manager.IsHost || !manager.IsServer && peer == NetworkManager.ServerClientId && wireReady || manager.IsServer && readyPeers.Contains(peer) && IsPeer(peer) && (!cloudGateEnabled && !recipeDirect && signedAdmission == null || identities.ContainsKey(peer)));

        private DynValue Call(ulong peer, string name, DynValue payload, double timeout, string direction)
        {
            RequireWire(peer, direction);
            if (requests.Count >= 64) throw new InvalidOperationException("Too many outstanding RPCs.");
            var endpoint = GetEndpoint(rpcEndpoints, name, direction);
            var data = ConvertFields(endpoint, payload, true);
            if (direction == "client" && !ReferencesVisible(endpoint, data, peer)) throw new ArgumentException("A network reference is not visible to the target client.");
            var id = checked(++nextRequest);
            var deadline = scheduler.RealTime + timeout;
            var owner = scheduler.CurrentScope ?? root;
            var request = new Request(peer, name, endpoint.Result);
            request.Operation = scheduler.CreateOperation(owner, op =>
            {
                if (wireScope == null || !PeerReady(peer)) throw new InvalidOperationException("RPC peer disconnected.");
                if (scheduler.RealTime >= deadline) throw new TimeoutException("RPC timed out.");
            }, () => requests.Remove(id));
            requests.Add(id, request);
            try { Send(peer, Kind.Request, id, name, data); }
            catch { request.Operation.Dispose(); throw; }
            return scheduler.Token(request.Operation);
        }
        private void SendMessage(ulong peer, string name, DynValue payload, string direction)
        {
            RequireWire(peer, direction);
            var endpoint = GetEndpoint(messageEndpoints, name, direction);
            var data = ConvertFields(endpoint, payload, true);
            if (direction == "client" && !ReferencesVisible(endpoint, data, peer)) throw new ArgumentException("A network reference is not visible to the target client.");
            Send(peer, Kind.Message, 0, name, data);
        }
        private void Send(ulong peer, Kind kind, ulong id, string name, DynValue value) => SendBytes(peer, NetworkWireCodec.Encode(kind, id, name, value));
        private void SendTransient(ulong peer, Kind kind, ulong id, string name, DynValue value)
        {
            var bytes = NetworkWireCodec.Encode(kind, id, name, value);
            if (bytes.Length > 1024) throw new ArgumentException("Transient packet exceeds 1024 bytes.");
            SendBytes(peer, bytes, NetworkDelivery.UnreliableSequenced);
        }
        private void SendBytes(ulong peer, byte[] bytes, NetworkDelivery delivery = NetworkDelivery.ReliableFragmentedSequenced)
        {
            if (wireManager == null || wireScope == null) throw new InvalidOperationException("Network protocol is stopped.");
            if (manager.IsHost && peer == manager.LocalClientId) { Enqueue(peer, bytes); return; }
            using var writer = new FastBufferWriter(bytes.Length, Allocator.Temp);
            foreach (var value in bytes) writer.WriteValueSafe(value);
            wireManager.SendNamedMessage(WireChannel, peer, writer, delivery);
        }
        private void Receive(ulong sender, FastBufferReader reader)
        {
            try
            {
                if (wireScope == null || !IsPeer(sender)) return;
                var length = reader.Length - reader.Position;
                if (length < 13 || length > NetworkWireCodec.MaxPacket || !AllowPacket(sender, length)) return;
                var bytes = new byte[length];
                for (var i = 0; i < length; i++) reader.ReadValueSafe(out bytes[i]);
                Enqueue(sender, bytes);
            }
            catch (Exception) { WarnWire("Malformed network packet dropped."); }
        }
        private bool IsPeer(ulong sender) => manager != null && (manager.IsServer ? manager.ConnectedClientsIds.Contains(sender) && (!admissionEnabled && !recipeDirect || sender == NetworkManager.ServerClientId || admitted.Contains(sender)) : sender == NetworkManager.ServerClientId);
        private bool AllowPacket(ulong sender, int bytes)
        {
            // The server is trusted by clients; clients are limited before allocating or decoding.
            if (!manager.IsServer || sender == NetworkManager.ServerClientId) return true;
            if (!peerBudgets.TryGetValue(sender, out var budget))
            {
                if (peerBudgets.Count >= 256) return false;
                peerBudgets.Add(sender, budget = new PeerBudget());
            }
            if (scheduler.RealTime - budget.Start >= 1) { budget.Start = scheduler.RealTime; budget.Count = 0; budget.Bytes = 0; }
            if (budget.Count >= 64 || budget.Bytes + bytes > 131072) return false;
            budget.Count++; budget.Bytes += bytes; return true;
        }
        private void Enqueue(ulong sender, byte[] bytes)
        {
            if (inbox.Count >= 256 || inboxBytes + bytes.Length > 1048576) { WarnWire("Lua network inbox capacity exceeded."); return; }
            inbox.Enqueue((sender, bytes)); inboxBytes += bytes.Length;
        }
        private void WarnWire(string message) { if (!wireWarning) { wireWarning = true; log.Warning(message); } }

        private void StartWire()
        {
            if (wireScope != null) return;
            var native = manager.CustomMessagingManager ?? throw new InvalidOperationException("NGO custom messaging is unavailable.");
            wireScope = root.CreateChild("network-session");
            wireManager = native;
            try { native.RegisterNamedMessageHandler(WireChannel, Receive); }
            catch { StopWire(); throw; }
            wireReady = manager.IsServer;
            nextHello = 0; wireWarning = false; nextRequest = 0;
            if (manager.IsHost) readyPeers.Add(manager.LocalClientId);
            StartNetworkScenes();
            QueueRoleStart();
        }
        private void StopWire()
        {
            if (wireScope == null) return;
            var failures = new List<Exception>();
            void Release(Action action)
            {
                try { action(); }
                catch (Exception exception) { failures.Add(exception); }
            }
            Release(StopVariableSync);
            Release(StopControls);
            Release(StopRecipes);
            Release(ClearAdmissionPeers);
            Release(StopNetworkScenes);
            Release(QueueRoleStop);
            Release(() => wireManager?.UnregisterNamedMessageHandler(WireChannel));
            wireManager = null; wireReady = false;
            foreach (var request in requests.Values.ToArray()) Release(() => request.Operation.Fail(new InvalidOperationException("Network session stopped.")));
            foreach (var invocation in invocations.ToArray()) Release(invocation.Operation.Dispose);
            invocations.Clear(); requests.Clear(); inbox.Clear(); inboxBytes = 0; peerBudgets.Clear(); readyPeers.Clear(); lastIncomingRequest.Clear(); variables.Clear();
            var scope = wireScope; wireScope = null;
            Release(scope.Dispose);
            if (failures.Count != 0) throw new AggregateException("Network wire cleanup failed.", failures);
        }
        private void DropWirePeer(ulong id)
        {
            CancelReconnect(id, false);
            variableSyncRate.Remove(id);
            RevokeControl(id, false);
            readyPeers.Remove(id); peerBudgets.Remove(id); lastIncomingRequest.Remove(id);
            foreach (var request in requests.Values.Where(x => x.Peer == id).ToArray()) request.Operation.Fail(new InvalidOperationException("RPC peer disconnected."));
            foreach (var invocation in invocations.Where(x => x.Peer == id)) invocation.Operation.Dispose();
            RemovePeerVariables(id);
        }
        private void PollWire()
        {
            if (wireScope == null) return;
            if (manager == null || !manager.IsListening || manager.ShutdownInProgress || !manager.IsServer && !manager.IsConnectedClient) { StopWire(); return; }
            if (!wireReady && scheduler.RealTime >= nextHello)
            {
                nextHello = scheduler.RealTime + 0.75;
                try { Send(NetworkManager.ServerClientId, Kind.Hello, 0, "", cloudTicket == null ? DynValue.Nil : DynValue.NewString(cloudTicket)); }
                catch (Exception) { WarnWire("Lua protocol handshake send failed."); }
            }
            var count = Math.Min(inbox.Count, 48);
            for (var i = 0; i < count && inbox.Count > 0; i++)
            {
                var incoming = inbox.Dequeue(); inboxBytes -= incoming.Bytes.Length;
                if (!IsPeer(incoming.Sender)) continue;
                try { Process(incoming.Sender, NetworkWireCodec.Decode(script, incoming.Bytes)); }
                catch (Exception) { WarnWire("Invalid or unauthorized Lua network packet dropped."); }
            }
            foreach (var invocation in invocations.ToArray())
            {
                if (!invocation.Operation.IsDone && !invocation.Scope.CanExecuteScript) invocation.Operation.Dispose();
                if (!invocation.Operation.IsDone) continue;
                invocations.Remove(invocation);
                try
                {
                    if (invocation.Id != 0 && PeerReady(invocation.Peer))
                    {
                        if (invocation.Operation.Error != null || !invocation.Scope.CanExecuteScript) Send(invocation.Peer, Kind.Failure, invocation.Id, invocation.Name, DynValue.NewString("Remote handler failed or timed out."));
                        else
                        {
                            try
                            {
                                var value = ConvertWire(invocation.Endpoint.Result, invocation.Operation.Result, true);
                                if (manager.IsServer && invocation.Peer != NetworkManager.ServerClientId && invocation.Endpoint.Result == "networkObject" && (!TryFind(ParseId(value), out var obj) || !obj.IsNetworkVisibleTo(invocation.Peer))) throw new ArgumentException("Invisible result object.");
                                Send(invocation.Peer, Kind.Result, invocation.Id, invocation.Name, value);
                            }
                            catch (Exception) { Send(invocation.Peer, Kind.Failure, invocation.Id, invocation.Name, DynValue.NewString("Invalid remote result.")); }
                        }
                    }
                }
                catch (Exception) { WarnWire("Could not return RPC result."); }
                finally { try { invocation.Scope.Dispose(); } catch (Exception) { WarnWire("RPC scope cleanup failed."); } }
            }
        }
        private void Process(ulong sender, Packet packet)
        {
            if (packet.Type == Kind.VariableSyncRequest || packet.Type == Kind.VariableSyncBegin || packet.Type == Kind.VariableSyncEntry || packet.Type == Kind.VariableSyncEnd) { ReceiveVariableSync(sender, packet); return; }
            if (packet.Type == Kind.ControlPose) { ReceiveControlPose(sender, packet); return; }
            if (packet.Type == Kind.ControlCommand || packet.Type == Kind.ControlResult || packet.Type == Kind.ControlState) { ReceiveIntent(sender, packet); return; }
            if (packet.Type == Kind.ControlGrant || packet.Type == Kind.ControlInput) { ReceiveControl(sender, packet); return; }
            if (packet.Type == Kind.Hello)
            {
                if (!manager.IsServer || sender == NetworkManager.ServerClientId || packet.Id != 0 || packet.Name != "" || !AcceptHello(sender, packet.Value)) return;
                if (!readyPeers.Contains(sender))
                {
                    if (readyPeers.Count >= 256) return;
                    SyncVariables(sender); readyPeers.Add(sender);
                    if (cloudGateEnabled || recipeDirect || signedAdmission != null) PublishConnected(sender);
                    Emit("network.peerReady", Id(sender));
                    QueueReconnect(sender);
                }
                Send(sender, Kind.Ready, 0, "", DynValue.Nil); return;
            }
            if (packet.Type == Kind.Ready)
            {
                if (!wireReady && !manager.IsServer && sender == NetworkManager.ServerClientId && packet.Id == 0 && packet.Name == "" && packet.Value.IsNil()) { wireReady = true; cloudTicket = null; ClearClientConnectionCredential(); Emit("network.ready", DynValue.True); }
                return;
            }
            if (packet.Type == Kind.Variable || packet.Type == Kind.RemoveVariable)
            {
                if (!manager.IsServer && sender == NetworkManager.ServerClientId && packet.Id == 0) ReceiveVariable(packet);
                return;
            }
            if (!PeerReady(sender)) return;
            if (packet.Type == Kind.Result || packet.Type == Kind.Failure)
            {
                if (requests.TryGetValue(packet.Id, out var request) && request.Peer == sender && request.Name == packet.Name)
                {
                    if (packet.Type == Kind.Failure) request.Operation.Fail(new InvalidOperationException("Remote RPC failed."));
                    else try
                    {
                        if (manager.IsServer && sender != NetworkManager.ServerClientId && request.Result == "networkObject" && (!TryFind(ParseId(packet.Value), out var obj) || !obj.IsNetworkVisibleTo(sender))) throw new ArgumentException("Invisible result object.");
                        request.Operation.Complete(ConvertWire(request.Result, packet.Value, false));
                    }
                    catch (Exception) { request.Operation.Fail(new InvalidOperationException("Invalid RPC response.")); }
                }
                return;
            }
            var rpc = packet.Type == Kind.Request;
            if ((!rpc && packet.Type != Kind.Message) || (rpc ? packet.Id == 0 : packet.Id != 0)) return;
            if (rpc)
            {
                if (lastIncomingRequest.TryGetValue(sender, out var last) && packet.Id <= last) return;
                lastIncomingRequest[sender] = packet.Id;
            }
            // A host loopback can target either role. For remote packets the native sender fixes the direction.
            var registry = rpc ? rpcEndpoints : messageEndpoints;
            var direction = manager.IsServer ? "server" : "client";
            if (manager.IsHost && sender == manager.LocalClientId && registry.TryGetValue(packet.Name, out var local)) direction = local.Direction;
            try
            {
                var endpoint = GetEndpoint(registry, Name(DynValue.NewString(packet.Name)), direction);
                if (endpoint.Handler.IsNil() || invocations.Count >= 64 || invocations.Count(x => x.Peer == sender) >= 8) throw new InvalidOperationException("Endpoint not available.");
                if (rpc && invocations.Any(x => x.Peer == sender && x.Id == packet.Id)) throw new InvalidOperationException("Duplicate request.");
                if (endpoint.Permission == "server" && sender != NetworkManager.ServerClientId) throw new InvalidOperationException("Server sender required.");
                if (manager.IsServer && !ReferencesVisible(endpoint, packet.Value, sender)) throw new InvalidOperationException("Invisible object reference.");
                var data = ConvertFields(endpoint, packet.Value, false);
                var ownerObject = endpoint.Permission == "owner" ? Resolve(data.Table.Get(endpoint.OwnerField)) : null;
                if (endpoint.Permission == "owner" && (ownerObject == null || ownerObject.OwnerClientId != sender)) throw new InvalidOperationException("Owner sender required.");
                var scope = wireScope.CreateChild("rpc:" + packet.Name);
                try
                {
                    scope.IsolateScriptFailures = true;
                    scope.RestrictScopeAccess = true;
                    scope.ServerGameplay = direction == "server" && manager.IsServer;
                    var deadline = scheduler.RealTime + 30;
                    scope.ScriptExecutionGuard = () => !endpoint.Removed && endpoint.Scope.CanExecuteScript && wireScope != null && PeerReady(sender) && scheduler.RealTime < deadline &&
                        (endpoint.Permission != "owner" || ownerObject != null && ownerObject.IsSpawned && ownerObject.OwnerClientId == sender);
                    scope.Track(endpoint.Scope.TrackDependency(scope));
                    var operation = scheduler.Start(endpoint.Handler, scope, false, Context(sender, direction, scope), data);
                    invocations.Add(new Invocation(sender, packet.Id, packet.Name, endpoint, operation, scope, deadline));
                }
                catch { scope.Dispose(); throw; }
            }
            catch (Exception) { if (rpc) Send(sender, Kind.Failure, packet.Id, packet.Name, DynValue.NewString("RPC rejected.")); }
        }
        private bool ReferencesVisible(Endpoint endpoint, DynValue payload, ulong peer)
        {
            if (peer == NetworkManager.ServerClientId) return true;
            var table = Table(payload);
            foreach (var field in endpoint.Fields)
                if (field.Value == "networkObject" && (!TryFind(ParseId(table.Get(field.Key)), out var obj) || !obj.IsNetworkVisibleTo(peer))) return false;
            return true;
        }
        private DynValue Context(ulong sender, string direction, ResourceScope invocationScope)
        {
            var context = new Table(script); context.Set("sender", Id(sender)); context.Set("direction", DynValue.NewString(direction));
            context.Set("isServerSender", DynValue.NewBoolean(sender == NetworkManager.ServerClientId));
            var session = wireScope;
            Bind(context, "owns", 2, 2, a =>
            {
                if (a[0].Type != DataType.Table || a[0].Table != context || wireScope != session || session.IsDisposed || invocationScope.IsDisposed || !IsPeer(sender)) return DynValue.False;
                return DynValue.NewBoolean(Resolve(a[1]).OwnerClientId == sender);
            });
            Bind(context, "getControlledCharacter", 1, 1, a =>
            {
                if (a[0].Type != DataType.Table || a[0].Table != context || manager == null || !manager.IsServer || wireScope != session || session.IsDisposed || invocationScope.IsDisposed || !PeerReady(sender)) return DynValue.Nil;
                return controls.TryGetValue(sender, out var assignment) && ValidControl(assignment) ? Wrap(assignment.Object) : DynValue.Nil;
            });
            return DynValue.NewTable(context);
        }
        private sealed class WireCleanup : IDisposable
        {
            private Action action;
            internal WireCleanup(Action action) => this.action = action;
            public void Dispose() { var callback = action; action = null; callback?.Invoke(); }
        }
        private sealed class Endpoint
        {
            internal readonly string Direction, Result, Permission, OwnerField;
            internal readonly Dictionary<string, string> Fields;
            internal readonly DynValue Handler;
            internal readonly ResourceScope Scope;
            internal ResourceScope.Registration Registration;
            internal bool Removed;
            internal Endpoint(string direction, Dictionary<string, string> fields, string result, DynValue handler, ResourceScope scope, string permission, string ownerField)
            { Direction = direction; Fields = fields; Result = result; Handler = handler; Scope = scope; Permission = permission; OwnerField = ownerField; }
        }
        private sealed class Request
        {
            internal readonly ulong Peer;
            internal readonly string Name, Result;
            internal LuaOperation Operation;
            internal Request(ulong peer, string name, string result) { Peer = peer; Name = name; Result = result; }
        }
        private sealed class Invocation
        {
            internal readonly ulong Peer, Id;
            internal readonly string Name;
            internal readonly Endpoint Endpoint;
            internal readonly LuaOperation Operation;
            internal readonly ResourceScope Scope;
            internal readonly double Deadline;
            internal Invocation(ulong peer, ulong id, string name, Endpoint endpoint, LuaOperation operation, ResourceScope scope, double deadline)
            { Peer = peer; Id = id; Name = name; Endpoint = endpoint; Operation = operation; Scope = scope; Deadline = deadline; }
        }
        private sealed class PeerBudget { internal double Start; internal int Count, Bytes; }
    }
}
