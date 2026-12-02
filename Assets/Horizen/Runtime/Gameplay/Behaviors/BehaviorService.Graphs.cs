using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using Horizen.Assets;
using Horizen.Entities;
using Horizen.Gameplay.Behaviors.Graphs;
using Horizen.Lifetimes;
using Horizen.Networking;
using Horizen.Persistence;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Unity.Behavior;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using Object = UnityEngine.Object;

namespace Horizen.Gameplay.Behaviors
{
    internal sealed partial class BehaviorService
    {
        private readonly AssetService assets;
        private readonly LuaScheduler scheduler;
        private readonly HashSet<NativeChannel> channels = new HashSet<NativeChannel>();
        private readonly Queue<(NativeChannel Channel, BlackboardVariable[] Values)> channelMessages = new Queue<(NativeChannel, BlackboardVariable[])>();
        private const int MaximumNativeState = 1024 * 1024;

        /// <summary>Registers trusted native graph assets, native event channels and checkpoint operations.</summary>
        private void RegisterGraphExtensions(Table module)
        {
            Bind(module, "loadGraph", 1, 2, args => LoadGraph(String(args[0]), scope(args, 1)));
            Bind(module, "loadChannel", 1, 2, args => LoadChannel(String(args[0]), scope(args, 1)));
            Bind(module, "getGraphInfo", 1, 1, args =>
            {
                var template = ResolveTemplate(args[0]);
                var result = new Table(script);
                result.Set("name", DynValue.NewString(template.Graph.name));
                result.Set("authored", DynValue.NewBoolean(template.Authored));
                result.Set("offlineOnly", DynValue.NewBoolean(template.RequiresOffline));
                if (template.GraphKey != null) result.Set("checkpointKey", DynValue.NewString(template.GraphKey));
                var schema = new Table(script);
                foreach (var variable in template.Graph.BlackboardReference.Blackboard.Variables)
                {
                    var name = BehaviorValues.Name(variable.Type);
                    if (name != null) schema.Set(variable.Name, DynValue.NewString(name));
                }
                result.Set("blackboard", DynValue.NewTable(schema));
                return DynValue.NewTable(result);
            });
        }

        private string DefinitionKey(Table definition)
        {
            try
            {
                // Include the current named-subgraph definitions so changed definitions invalidate old checkpoints.
                var content = new Table(script);
                content.Set("definition", DynValue.NewTable(definition));
                var named = new Table(script);
                foreach (var pair in subgraphs) named.Set(pair.Key, pair.Value.Root);
                content.Set("subgraphs", DynValue.NewTable(named));
                using var sha = SHA256.Create();
                return "lua:" + BitConverter.ToString(sha.ComputeHash(LuaDataCodec.Encode(DynValue.NewTable(content)))).Replace("-", "").ToLowerInvariant();
            }
            catch (Exception) { return null; } // Live handles/functions cannot be included in a portable identity.
        }

        private bool ContainsDynamicGraph(Node root)
        {
            return EnumerateNative(root).Any(node => node.GetType().FullName == "Unity.Behavior.RunSubgraphDynamic");
        }

        private static IEnumerable<Node> EnumerateNative(Node root)
        {
            var visited = new HashSet<Node>();
            var pending = new Stack<Node>();
            if (root != null) pending.Push(root);
            while (pending.Count != 0)
            {
                var node = pending.Pop();
                if (node == null || !visited.Add(node)) continue;
                if (visited.Count > 4096) throw new ScriptRuntimeException("Native graph inspection limit exceeded.");
                yield return node;
                foreach (var child in NativeBehaviorAdapter.Children(node).Reverse()) pending.Push(child);
            }
        }

        private void IndexAuthored(Instance instance)
        {
            instance.Nodes.Clear();
            var moduleIndex = 0;
            foreach (var root in adapter.Roots(instance.Runtime))
            {
                foreach (var node in EnumerateNative(root))
                {
                    var id = moduleIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + adapter.Read(node, "ID");
                    if (!instance.Nodes.TryAdd(id, node)) throw new InvalidOperationException("Duplicate native graph node ID.");
                }
                moduleIndex++;
            }
        }

        private DynValue LoadScoped(string address, string type, ResourceScope owner, Func<AssetLease, ResourceScope, DynValue> finish)
        {
            if (disposed || owner.IsDisposed || address.Length == 0 || address.Length > 512) throw new ScriptRuntimeException("Invalid behavior asset request.");
            var lifetime = owner.CreateChild(type + ":" + address);
            var success = false;
            try
            {
                var load = assets.Load(address, type, lifetime);
                return scheduler.Token(scheduler.CreateOperation(lifetime, operation =>
                {
                    if (!load.IsDone) return;
                    if (load.Error != null) throw new InvalidOperationException(load.Error);
                    var result = finish(assets.Resolve(load.Result), lifetime);
                    success = true;
                    operation.Complete(result);
                }, () => { if (!success) lifetime.Dispose(); }));
            }
            catch { lifetime.Dispose(); throw; }
        }

        private DynValue LoadGraph(string address, ResourceScope owner)
        {
            return LoadScoped(address, "behaviorGraph", owner, (lease, lifetime) =>
            {
                if (disposed || templates.Count >= 128 || lease.Value is not BehaviorGraph source || source == null || adapter.Root(source) == null || source.BlackboardReference == null)
                    throw new ScriptRuntimeException("Invalid authored BehaviorGraph asset or template capacity exceeded.");
                if (!source.BlackboardReference.GetVariable("Self", out BlackboardVariable self) || self.Type != typeof(GameObject) || adapter.IsShared(source.BlackboardReference, self))
                    throw new ScriptRuntimeException("Authored graphs require a native GameObject Self variable.");
                var count = adapter.Roots(source).Sum(root => EnumerateNative(root).Count());
                if (count > 4096) throw new ScriptRuntimeException("Native graph inspection limit exceeded.");
                // The package can retain source assets in pooled dynamic graph instances. Pin them for the VM lifetime.
                assets.RetainWorldAsset(lease);
                var graph = Object.Instantiate(source);
                graph.hideFlags = HideFlags.DontSave;
                var token = new Table(script);
                token.Set("name", DynValue.NewString(source.name));
                token.Set("nodeCount", DynValue.NewNumber(count));
                var template = new Template(this, graph, new Dictionary<string, string>(), token)
                {
                    Authored = true,
                    RequiresOffline = true,
                    NativeAsset = source,
                    GraphKey = "asset:" + address + ":" + adapter.Read(adapter.Root(source), "ID")
                };
                try
                {
                    template.Owner = lifetime;
                    template.Registration = lifetime.Track(template);
                    templates.Add(token, template);
                    return DynValue.NewTable(token);
                }
                catch { template.Dispose(); throw; }
            });
        }

        /// <summary>Updates a native RunSubgraphDynamic operand outside graph traversal; the package owns restart and release.</summary>
        private DynValue SetSubgraph(Instance instance, string id, Template template)
        {
            instance.RequireAuthority();
            if (instance.ServerScope != null || instance.Authored || template.NativeAsset == null || !instance.Nodes.TryGetValue(id, out var node) || node.GetType().FullName != "Unity.Behavior.RunSubgraphDynamic")
                throw new ScriptRuntimeException("Expected an offline compiled nativeSubgraph slot and an Addressable graph template.");
            var source = template.NativeAsset;
            // Captured source remains leased independently of the public template handle.
            return scheduler.Token(scheduler.CreateOperation(instance.Signals.LuaScope, operation =>
            {
                if (!instance.Alive || !instance.HasAuthority || source == null || !instance.Nodes.TryGetValue(id, out var current) || current != node)
                    throw new ScriptRuntimeException("Subgraph slot expired.");
                var bindings = (List<DynamicBlackboardVariableOverride>)adapter.Read(node, "DynamicOverrides");
                foreach (var binding in bindings)
                {
                    if (!source.BlackboardReference.GetVariable(binding.Name, out BlackboardVariable target) || target.Type != binding.Variable.Type || adapter.IsShared(source.BlackboardReference, target))
                        throw new ScriptRuntimeException("Missing, incompatible or shared subgraph variable: " + binding.Name);
                }
                var variable = (BlackboardVariable<BehaviorGraph>)adapter.Read(node, "SubgraphVariable");
                variable.Value = source;
                operation.Complete(DynValue.True);
            }));
        }

        /// <summary>Captures a compiled graph and its stable-reference blackboard for world reconstruction.</summary>
        internal DynValue CaptureWorldGraph(EntityRecord entity, DynValue references)
        {
            if (!instances.TryGetValue(entity.Id, out var instance)) return DynValue.Nil;
            if (instance.PortableDefinition == null || instance.PortableDefinition.IsNil())
                throw new InvalidOperationException("World archive requires a portable compiled graph definition.");
            if (instance.Agent.BlackboardReference.Blackboard.Variables.Any(variable => variable.Name != "Self" && !Portable(variable.Type) && !StableEntityReferences.Supported(variable.Type)))
                throw new InvalidOperationException("World archive cannot restore an unsupported blackboard type.");
            var row = new Table(script);
            row.Set("definition", LuaDataCodec.Copy(script, instance.PortableDefinition));
            row.Set("checkpoint", CaptureCheckpoint(instance, references));
            row.Set("running", DynValue.NewBoolean(instance.Runtime.IsRunning));
            return DynValue.NewTable(row);
        }

        internal void RestoreWorldGraph(EntityRecord entity, Table row, DynValue references, ResourceScope owner)
        {
            var template = ResolveTemplate(Compile(Table(row.Get("definition")), owner));
            try
            {
                var options = new Table(script);
                options.Set("start", DynValue.False);
                Attach(entity, template, DynValue.NewTable(options), owner);
                RestoreCheckpoint(instances[entity.Id], row.Get("checkpoint"), false, references);
            }
            finally { template.Dispose(); }
        }

        internal void StartWorldGraph(EntityRecord entity) => instances[entity.Id].Start();

        private static bool Portable(Type type) => type == typeof(bool) || type == typeof(int) || type == typeof(float) || type == typeof(string) || type == typeof(Vector2) || type == typeof(Vector3) || type == typeof(Vector4) || type == typeof(Quaternion) || type == typeof(Color) || type == typeof(Rect);

        private DynValue CaptureCheckpoint(Instance instance, DynValue references)
        {
            instance.RequireAuthority();
            if (instance.GraphKey == null || instance.Authored || instance.RequiresOffline)
                throw new ScriptRuntimeException("Portable checkpoints require a plain Lua graph definition without native subgraphs.");
            var stable = references.IsNil() ? null : new StableEntityReferences(script, entities, references);
            var board = new Table(script);
            foreach (var variable in instance.Agent.BlackboardReference.Blackboard.Variables)
            {
                if (variable.Name == "Self" || !Portable(variable.Type) && (stable == null || !StableEntityReferences.Supported(variable.Type))) continue;
                var entry = new Table(script);
                entry.Set("type", DynValue.NewString(BehaviorValues.Name(variable.Type)));
                var reference = stable != null && StableEntityReferences.Supported(variable.Type);
                var encoded = reference ? stable.Encode(variable.Type, variable.ObjectValue) : values.Lua(variable.ObjectValue, variable.Type);
                values.Convert(variable.Type, reference ? stable.Decode(variable.Type, encoded) : encoded); // Ensure the captured value is restorable.
                entry.Set("value", encoded);
                board.Set(variable.Name, DynValue.NewTable(entry));
            }
            var checkpoint = new Table(script);
            checkpoint.Set("schema", DynValue.NewNumber(stable == null ? 1 : 2));
            checkpoint.Set("graph", DynValue.NewString(instance.GraphKey));
            checkpoint.Set("status", DynValue.NewString(instance.Status));
            checkpoint.Set("blackboard", DynValue.NewTable(board));
            return LuaDataCodec.Copy(script, DynValue.NewTable(checkpoint));
        }

        /// <summary>Validates the entire checkpoint before replacing portable variables; resumes at the graph root.</summary>
        private DynValue RestoreCheckpoint(Instance instance, DynValue input, bool restart, DynValue references)
        {
            instance.RequireAuthority();
            if (instance.Runtime.IsRunning || instance.GraphKey == null || instance.Authored || instance.RequiresOffline)
                throw new ScriptRuntimeException("Stop a compatible Lua graph before restoring a checkpoint.");
            var checkpoint = Table(LuaDataCodec.Copy(script, input));
            BehaviorCompiler.Keys(checkpoint, "schema", "graph", "status", "blackboard");
            var version = BehaviorValues.Integer(checkpoint.Get("schema"), 1, 2);
            if (String(checkpoint.Get("graph")) != instance.GraphKey || version == 2 && references.IsNil() || version == 1 && !references.IsNil()) throw new ScriptRuntimeException("Checkpoint identity or reference schema mismatch.");
            var stable = version == 2 ? new StableEntityReferences(script, entities, references) : null;
            var board = Table(checkpoint.Get("blackboard"));
            var expected = instance.Agent.BlackboardReference.Blackboard.Variables.Where(v => v.Name != "Self" && (Portable(v.Type) || stable != null && StableEntityReferences.Supported(v.Type))).ToArray();
            if (board.Pairs.Count() != expected.Length) throw new ScriptRuntimeException("Checkpoint blackboard schema mismatch.");
            var changes = new List<(BlackboardVariable Variable, object Before, object After)>();
            foreach (var variable in expected)
            {
                var entry = Table(board.Get(variable.Name));
                BehaviorCompiler.Keys(entry, "type", "value");
                if (String(entry.Get("type")) != BehaviorValues.Name(variable.Type)) throw new ScriptRuntimeException("Checkpoint type mismatch: " + variable.Name);
                var value = entry.Get("value");
                if (stable != null && StableEntityReferences.Supported(variable.Type)) value = stable.Decode(variable.Type, value);
                changes.Add((variable, variable.ObjectValue, values.Convert(variable.Type, value)));
            }
            try { foreach (var change in changes) change.Variable.ObjectValue = change.After; }
            catch
            {
                foreach (var change in changes) change.Variable.ObjectValue = change.Before;
                throw;
            }
            if (restart) instance.Start();
            return DynValue.True;
        }

        /// <summary>Opaque in-memory native state capture; never deserializes JSON supplied by Lua or a save file.</summary>
        private DynValue CaptureNativeState(Instance instance)
        {
            instance.RequireAuthority();
            if (!instance.Authored || instance.ServerScope != null) throw new ScriptRuntimeException("Native runtime snapshots require a trusted authored offline graph.");
            if (instance.Nodes.Values.Any(node => node.GetType().Assembly != typeof(BehaviorGraph).Assembly || node.GetType().FullName == "Unity.Behavior.RunSubgraphDynamic")) throw new ScriptRuntimeException("Native snapshots currently require built-in nodes and no dynamic subgraphs.");
            if (instance.NativeSnapshot == null && instances.Values.Count(item => item.NativeSnapshot != null) >= 16) throw new ScriptRuntimeException("Native snapshot capacity exceeded.");
            var resolver = new NativeObjectResolver();
            var data = instance.Agent.Serialize(new RuntimeSerializationUtility.JsonBehaviorSerializer(), resolver);
            if (string.IsNullOrEmpty(data) || data.Length > MaximumNativeState) throw new ScriptRuntimeException("Native snapshot exceeds its memory limit.");
            var token = new Table(script);
            token.Set("status", DynValue.NewString(instance.Status));
            instance.NativeSnapshot = new NativeStateSnapshot(token, data, resolver, instance.Status != "Stopped");
            return DynValue.NewTable(token);
        }

        private DynValue RestoreNativeState(Instance instance, DynValue token)
        {
            instance.RequireAuthority();
            var snapshot = instance.NativeSnapshot;
            if (!instance.Authored || instance.ServerScope != null || snapshot == null || token.Type != DataType.Table || token.Table != snapshot.Token || instance.Runtime.IsRunning)
                throw new ScriptRuntimeException("Stop the original authored agent and provide its latest native snapshot handle.");
            snapshot.Resolver.Validate();
            instance.NativeSnapshot = null;
            try
            {
                instance.Agent.enabled = false;
                instance.Agent.Deserialize(snapshot.Data, new RuntimeSerializationUtility.JsonBehaviorSerializer(), snapshot.Resolver);
                instance.Runtime = instance.Agent.Graph;
                if (instance.Runtime == null || instance.Agent.BlackboardReference == null) throw new InvalidOperationException("Native deserialization did not produce a graph.");
                instance.Signals.Blackboard = instance.Agent.BlackboardReference;
                IndexAuthored(instance);
                instance.ResumeNative(snapshot.WasStarted);
                return DynValue.True;
            }
            catch { instance.Dispose(); throw; }
        }

        private sealed class NativeStateSnapshot
        {
            internal readonly Table Token;
            internal readonly string Data;
            internal readonly NativeObjectResolver Resolver;
            internal readonly bool WasStarted;
            internal NativeStateSnapshot(Table token, string data, NativeObjectResolver resolver, bool wasStarted)
            {
                Token = token;
                Data = data;
                Resolver = resolver;
                WasStarted = wasStarted;
            }
        }

        /// <summary>Session-local object map for Unity's trusted serializer. IDs cannot be resolved outside this snapshot.</summary>
        private sealed class NativeObjectResolver : RuntimeSerializationUtility.IUnityObjectResolver<string>
        {
            private readonly Dictionary<string, Object> objects = new Dictionary<string, Object>(StringComparer.Ordinal);
            public string Map(Object obj)
            {
                if (obj == null) return null;
                var key = EntityId.ToULong(obj.GetEntityId()).ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!objects.ContainsKey(key) && objects.Count >= 4096) throw new InvalidOperationException("Native snapshot reference limit exceeded.");
                objects[key] = obj;
                return key;
            }
            public T Resolve<T>(string key) where T : Object
            {
                if (key == null) return null;
                if (!objects.TryGetValue(key, out var value) || value == null || value is not T typed) throw new InvalidOperationException("Native snapshot object reference expired or changed type.");
                return typed;
            }
            internal void Validate()
            {
                foreach (var value in objects.Values) if (value == null) throw new ScriptRuntimeException("A referenced native snapshot object has expired.");
            }
        }

        private DynValue LoadChannel(string address, ResourceScope owner)
        {
            if (NetworkAuthority.SessionActive) throw new ScriptRuntimeException("Native event channels are offline-only.");
            return LoadScoped(address, "behaviorEventChannel", owner, (lease, lifetime) =>
            {
                if (disposed || NetworkAuthority.SessionActive || channels.Count >= 64 || lease.Value is not EventChannelBase channel || channel == null)
                    throw new ScriptRuntimeException("Native event channel unavailable.");
                var types = ChannelTypes(channel.GetType());
                var registration = new NativeChannel(this, channel, lifetime, types);
                lifetime.Track(registration);
                channels.Add(registration);
                try { return registration.Handle(); }
                catch { registration.Dispose(); throw; }
            });
        }

        private static Type[] ChannelTypes(Type concrete)
        {
            for (var type = concrete; type != null; type = type.BaseType)
            {
                if (type == typeof(EventChannel)) return Array.Empty<Type>();
                if (!type.IsGenericType || type.GetGenericTypeDefinition().FullName?.StartsWith("Unity.Behavior.EventChannel`", StringComparison.Ordinal) != true) continue;
                var parameters = type.GetGenericArguments();
                if (parameters.Length <= 4 && parameters.All(Portable)) return parameters;
                break;
            }
            throw new ScriptRuntimeException("Only native zero-argument or supported typed event channels are accepted.");
        }

        private BlackboardVariable EmptyVariable(Type type)
        {
            var value = type == typeof(string) ? (object)string.Empty : type == typeof(Quaternion) ? Quaternion.identity : Activator.CreateInstance(type);
            return values.Variable(type, values.Lua(value, type));
        }

        private void PollGraphExtensions()
        {
            var count = channelMessages.Count;
            for (var i = 0; i < count; i++)
            {
                var message = channelMessages.Dequeue();
                if (!message.Channel.Live || NetworkAuthority.SessionActive) continue;
                try { message.Channel.Channel.SendEventMessage(message.Values); }
                catch (Exception exception) { log.Warning("Native event delivery: " + exception.Message); }
            }
        }

        private void DisposeGraphExtensions()
        {
            channelMessages.Clear();
            foreach (var channel in channels.ToArray()) channel.Dispose();
        }

        private sealed class NativeChannel : IDisposable
        {
            private readonly BehaviorService service;
            private readonly ResourceScope lifetime;
            private readonly Type[] types;
            private readonly HashSet<Subscription> subscriptions = new HashSet<Subscription>();
            internal readonly EventChannelBase Channel;
            internal bool Live { get; private set; } = true;
            private int dropped;
            internal NativeChannel(BehaviorService service, EventChannelBase channel, ResourceScope lifetime, Type[] types)
            {
                this.service = service;
                Channel = channel;
                this.lifetime = lifetime;
                this.types = types;
            }
            internal DynValue Handle()
            {
                var table = new Table(service.script);
                void Method(string name, int min, int max, Func<CallbackArguments, DynValue> run)
                {
                    Bind(table, name, min + 1, max + 1, args =>
                    {
                        if (!Live || args[0].Type != DataType.Table || args[0].Table != table) throw new ScriptRuntimeException("Expected this live native event channel.");
                        return run(args);
                    });
                }
                Method("getTypes", 0, 0, args =>
                {
                    var list = new Table(service.script);
                    for (var i = 0; i < types.Length; i++) list.Set(i + 1, DynValue.NewString(BehaviorValues.Name(types[i])));
                    return DynValue.NewTable(list);
                });
                Method("getDropped", 0, 0, args => DynValue.NewNumber(dropped));
                Method("send", 1, 1, args =>
                {
                    ExecutionPolicy.RequireOwnership(lifetime);
                    if (NetworkAuthority.SessionActive || service.channelMessages.Count >= 128) return DynValue.False;
                    var input = Table(args[1]);
                    if (input.MetaTable != null || input.Length != types.Length || input.Pairs.Count() != types.Length) throw new ScriptRuntimeException("Native event signature mismatch.");
                    var operands = new BlackboardVariable[types.Length];
                    for (var i = 0; i < types.Length; i++) operands[i] = service.values.Variable(types[i], input.Get(i + 1));
                    service.channelMessages.Enqueue((this, operands));
                    return DynValue.True;
                });
                Method("bind", 2, 2, args =>
                {
                    ExecutionPolicy.RequireOwnership(lifetime);
                    var entity = service.entities.Resolve(args[1]);
                    var signal = String(args[2]);
                    if (NetworkAuthority.SessionActive || signal.Length == 0 || signal.Length > 512 || subscriptions.Count >= 128 || !service.instances.TryGetValue(entity.Id, out var instance) || !instance.Alive || !instance.HasAuthority || instance.ServerScope != null) throw new ScriptRuntimeException("Expected an authorized offline behavior agent and signal name.");
                    var subscriptionScope = instance.Signals.LuaScope;
                    ExecutionPolicy.RequireAllocation(subscriptionScope);
                    var operands = types.Select(service.EmptyVariable).ToArray();
                    var listener = Channel.CreateEventHandler(operands, () =>
                    {
                        if (!Live || NetworkAuthority.SessionActive || !instance.Alive || !instance.HasAuthority) return;
                        try
                        {
                            var data = new Table(service.script);
                            for (var i = 0; i < operands.Length; i++) data.Set(i + 1, service.values.Lua(operands[i].ObjectValue, types[i]));
                            var encoded = Convert.ToBase64String(LuaDataCodec.Encode(DynValue.NewTable(data)));
                            if (!instance.Signals.Send(signal, encoded)) dropped++;
                        }
                        catch (Exception) { dropped++; }
                    });
                    var subscription = new Subscription(this, listener);
                    try
                    {
                        Channel.RegisterListener(listener);
                        subscription.Ownership = subscriptionScope.Track(subscription);
                        subscriptions.Add(subscription);
                    }
                    catch { subscription.Dispose(); throw; }
                    var handle = new Table(service.script);
                    Bind(handle, "release", 1, 1, releaseArgs =>
                    {
                        if (releaseArgs[0].Type != DataType.Table || releaseArgs[0].Table != handle) throw new ScriptRuntimeException("Expected this subscription.");
                        ExecutionPolicy.RequireOwnership(subscriptionScope);
                        subscription.Dispose(); return DynValue.Nil;
                    });
                    return DynValue.NewTable(handle);
                });
                Method("release", 0, 0, args => { ExecutionPolicy.RequireOwnership(lifetime); Dispose(); return DynValue.Nil; });
                return DynValue.NewTable(table);
            }
            public void Dispose()
            {
                if (!Live) return;
                Live = false;
                foreach (var subscription in subscriptions.ToArray()) subscription.Dispose();
                service.channels.Remove(this);
                if (!lifetime.IsDisposed) lifetime.Dispose();
            }
            private sealed class Subscription : IDisposable
            {
                private readonly NativeChannel owner;
                private Delegate listener;
                internal ResourceScope.Registration Ownership;
                internal Subscription(NativeChannel owner, Delegate listener) { this.owner = owner; this.listener = listener; }
                public void Dispose()
                {
                    if (listener == null) return;
                    var current = listener;
                    listener = null;
                    Ownership?.Dispose();
                    owner.subscriptions.Remove(this);
                    if (owner.Channel != null) owner.Channel.UnregisterListener(current);
                }
            }
        }
    }
}
