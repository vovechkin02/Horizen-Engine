using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Core;
using Horizen.Assets;
using Horizen.Persistence;
using Horizen.Presentation;
using Horizen.Gameplay.Behaviors.Lua;
using Horizen.Gameplay.Behaviors.Graphs;
using Horizen.Scripting.Scheduling;
using Horizen.Networking.Scripting;
using Horizen.Characters;
using Horizen.Gameplay.Behaviors.Tasks;
using Horizen.Gameplay.Behaviors.Tactics;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Networking;
using MoonSharp.Interpreter;
using Unity.Behavior;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay.Behaviors
{
    /// <summary>Owns compiled graph templates and entity-scoped native BehaviorGraphAgents.</summary>
    internal sealed partial class BehaviorService : IDisposable
    {
        private readonly Script script;
        private readonly EntityService entities;
        private readonly CharacterService characters;
        private readonly IGameLog log;
        private readonly Func<CallbackArguments, int, ResourceScope> scope;
        private readonly NativeBehaviorAdapter adapter = new NativeBehaviorAdapter();
        private readonly BehaviorValues values;
        private readonly LuaBehaviorRegistry lua;
        private readonly NetworkService network;
        private readonly Dictionary<string, SubgraphRegistration> subgraphs = new Dictionary<string, SubgraphRegistration>(StringComparer.Ordinal);
        private readonly Dictionary<Table, Template> templates = new Dictionary<Table, Template>();
        private readonly Dictionary<long, Instance> instances = new Dictionary<long, Instance>();
        private bool disposed;
        private readonly BehaviorTaskServices taskServices;
        private readonly TacticalMatch tactics;

        internal BehaviorService(Script script, EntityService entities, CharacterService characters, NetworkService network, LuaScheduler scheduler, IGameLog log, Func<CallbackArguments, int, ResourceScope> scope, AssetService assets, PersistenceService persistence, PresentationService presentation)
        {
            this.script = script;
            this.assets = assets;
            this.scheduler = scheduler;
            this.entities = entities;
            this.characters = characters;
            this.log = log;
            this.scope = scope;
            values = new BehaviorValues(script, entities);
            this.network = network;
            network.BeforeControlAssigned = EndForPossession;
            characters.BeforeLocalControllerChange = EndForPossession;
            tactics = new TacticalMatch(script, entities, characters, network, scope);
            taskServices = new BehaviorTaskServices(entities, assets, persistence, presentation);
            lua = new LuaBehaviorRegistry(script, scheduler, values);
        }

        internal void Register()
        {
            tactics.Register();
            var module = new Table(script);
            script.Globals.Set("Behavior", DynValue.NewTable(module));
            Bind(module, "getTypes", 0, 0, args =>
            {
                var list = new Table(script);
                var i = 0;
                foreach (var name in BehaviorCompiler.AllTypes.Concat(lua.Names).Append("subgraph").Distinct().OrderBy(value => value, StringComparer.Ordinal)) list.Set(++i, DynValue.NewString(name));
                return DynValue.NewTable(list);
            });
            Bind(module, "describeTask", 1, 1, args =>
            {
                var name = String(args[0]);
                if (lua.TryGet(name, out var definition)) return lua.Describe(definition);
                var flow = BehaviorCompiler.DescribeFlow(script, name);
                if (!flow.IsNil()) return flow;
                var descriptor = CoreTaskCatalog.Get(name);
                var result = new Table(script);
                var arguments = new Table(script);
                foreach (var argument in descriptor.Arguments) arguments.Set(argument.Name, DynValue.NewString(argument.Type == typeof(object) ? "valueType" : BehaviorValues.Name(argument.Type)));
                result.Set("kind", DynValue.NewString("task"));
                result.Set("canonical", DynValue.NewString(name));
                result.Set("args", DynValue.NewTable(arguments));
                result.Set("output", descriptor.Result == null ? DynValue.Nil : DynValue.NewString(descriptor.Result == typeof(object) ? "valueType" : BehaviorValues.Name(descriptor.Result)));
                if (descriptor.Result == typeof(object) || descriptor.Arguments.Any(argument => argument.Type == typeof(object))) result.Set("requiresValueType", DynValue.True);
                var task = String(args[0]);
                if (task == "Unity/Vector2/GetXY" || task == "Unity/Vector3/GetXYZ")
                {
                    var outputs = new Table(script);
                    outputs.Set("x", DynValue.NewString("number")); outputs.Set("y", DynValue.NewString("number"));
                    if (task == "Unity/Vector3/GetXYZ") outputs.Set("z", DynValue.NewString("number"));
                    result.Set("outputs", DynValue.NewTable(outputs));
                }
                return DynValue.NewTable(result);
            });
            Bind(module, "getAccessors", 0, 0, args =>
            {
                var result = new Table(script); var properties = new Table(script); var methods = new Table(script);
                foreach (var name in CoreTaskCatalog.MemberNames.OrderBy(name => name, StringComparer.Ordinal)) properties.Set(name, DynValue.NewString(BehaviorValues.Name(CoreTaskCatalog.MemberType(name))));
                var index = 0; foreach (var name in CoreTaskCatalog.MethodNames.OrderBy(name => name, StringComparer.Ordinal)) methods.Set(++index, DynValue.NewString(name));
                result.Set("properties", DynValue.NewTable(properties)); result.Set("methods", DynValue.NewTable(methods));
                return DynValue.NewTable(result);
            });
            foreach (var item in new[] { ("registerAction", "action"), ("registerCondition", "condition"), ("registerModifier", "modifier"), ("registerComposite", "composite"), ("registerEvent", "event") })
                Bind(module, item.Item1, 2, 3, args => lua.Register(item.Item2, String(args[0]), Table(args[1]), scope(args, 2)));
            Bind(module, "unregister", 1, 1, args => DynValue.NewBoolean(lua.Unregister(String(args[0]))));
            Bind(module, "registerSubgraph", 2, 3, args =>
            {
                var name = String(args[0]);
                if (name.Length < 1 || name.Length > 96 || subgraphs.Count >= 128 || subgraphs.ContainsKey(name)) throw new ScriptRuntimeException("Invalid or duplicate subgraph name.");
                var root = NetworkWireCodec.Copy(script, args[1]);
                Table(root);
                var registration = new SubgraphRegistration(this, name, root);
                registration.Owner = scope(args, 2);
                registration.Ownership = registration.Owner.Track(registration);
                subgraphs.Add(name, registration);
                return DynValue.True;
            });
            Bind(module, "unregisterSubgraph", 1, 1, args =>
            {
                if (!subgraphs.TryGetValue(String(args[0]), out var registration)) return DynValue.False;
                ExecutionPolicy.RequireOwnership(registration.Owner);
                registration.Dispose(); return DynValue.True;
            });
            Bind(module, "migrateLegacy", 1, 2, args => MigrateLegacy(args[0], args.Count == 2 ? args[1] : DynValue.Nil));
            Bind(module, "validate", 1, 1, args =>
            {
                var graph = new BehaviorCompiler(adapter, values, lua, ResolveSubgraph).Compile(Table(args[0]), out _);
                NativeBehaviorAdapter.Destroy(graph); return DynValue.True;
            });
            Bind(module, "serialize", 1, 1, args =>
            {
                Table(args[0]);
                var bytes = NetworkWireCodec.Encode(NetworkWireCodec.Kind.Message, 0, "behavior", args[0]);
                var graph = new BehaviorCompiler(adapter, values, lua, ResolveSubgraph).Compile(Table(args[0]), out _);
                NativeBehaviorAdapter.Destroy(graph);
                return DynValue.NewString(Convert.ToBase64String(bytes));
            });
            Bind(module, "deserialize", 1, 1, args =>
            {
                var encoded = String(args[0]);
                if (encoded.Length > 11000) throw new ScriptRuntimeException("Serialized behavior is too large.");
                var packet = NetworkWireCodec.Decode(script, Convert.FromBase64String(encoded));
                if (packet.Type != NetworkWireCodec.Kind.Message || packet.Id != 0 || packet.Name != "behavior" || packet.Value.Type != DataType.Table) throw new ScriptRuntimeException("Invalid serialized behavior definition.");
                return packet.Value;
            });
            RegisterGraphExtensions(module);
            Bind(module, "replace", 2, 3, args => ReplaceGraph(entities.Resolve(args[0]), Table(args[1]), args.Count == 3 ? args[2] : DynValue.Nil));
            Bind(module, "compile", 1, 2, args => Compile(Table(args[0]), scope(args, 1)));
            Bind(module, "release", 1, 1, args => { var template = ResolveTemplate(args[0]); ExecutionPolicy.RequireOwnership(template.Owner); template.Dispose(); return DynValue.Nil; });
            Bind(module, "canAttach", 1, 1, args =>
            {
                var entity = entities.Resolve(args[0]);
                return DynValue.NewBoolean(!disposed && Application.isPlaying && entity.Alive && entity.Object.activeInHierarchy && !instances.ContainsKey(entity.Id) && !replacements.ContainsKey(entity.Id) && entity.Object.GetComponent<BehaviorGraphAgent>() == null && entity.Object.GetComponent<BehaviorSignalRelay>() == null && (NetworkAuthority.SessionActive ? network.BehaviorScope(entity.Object) != null : !entity.NetworkBound && !NetworkAuthority.SessionActive && !NetworkAuthority.IsNetworked(entity.Object) && !NetworkAuthority.IsRecipeSimulation(entity.Object) && entity.Object.GetComponentInChildren<Unity.Netcode.NetworkObject>(true) == null));
            });
            Bind(module, "attach", 2, 4, args => Attach(entities.Resolve(args[0]), ResolveTemplate(args[1]), args.Count > 2 ? args[2] : DynValue.Nil, scope(args, 3)));
            Bind(module, "get", 1, 1, args => instances.TryGetValue(entities.Resolve(args[0]).Id, out var instance) && instance.Alive ? instance.Handle : DynValue.Nil);
            Bind(module, "detach", 1, 1, args =>
            {
                var entity = entities.Resolve(args[0]);
                var cancelled = replacements.TryGetValue(entity.Id, out var replacement);
                if (cancelled)
                {
                    ExecutionPolicy.RequireMutation(replacement.Owner);
                    replacement.Dispose();
                }
                if (!instances.TryGetValue(entity.Id, out var instance)) return DynValue.NewBoolean(cancelled);
                ExecutionPolicy.RequireOwnership(instance.Signals.LuaScope);
                instance.Dispose();
                return DynValue.True;
            });
        }

        private Table ResolveSubgraph(string name)
        {
            if (!subgraphs.TryGetValue(name, out var registration)) throw new ScriptRuntimeException("Unknown registered subgraph: " + name);
            return Table(NetworkWireCodec.Copy(script, registration.Root));
        }

        private sealed class SubgraphRegistration : IDisposable
        {
            private readonly BehaviorService service;
            private readonly string name;
            internal readonly DynValue Root;
            internal ResourceScope.Registration Ownership;
            internal ResourceScope Owner;
            internal SubgraphRegistration(BehaviorService service, string name, DynValue root)
            { this.service = service; this.name = name; Root = root; }
            public void Dispose()
            {
                Ownership?.Dispose();
                if (service.subgraphs.TryGetValue(name, out var current) && current == this) service.subgraphs.Remove(name);
            }
        }

        private DynValue Compile(Table definition, ResourceScope owner)
        {
            if (disposed || owner.IsDisposed || templates.Count >= 128) throw new ScriptRuntimeException("Behavior template service closed or capacity exceeded.");
            var graph = new BehaviorCompiler(adapter, values, lua, ResolveSubgraph).Compile(definition, out var paths);
            var table = new Table(script);
            table.Set("name", DynValue.NewString(graph.name));
            table.Set("nodeCount", DynValue.NewNumber(paths.Count));
            var template = new Template(this, graph, paths, table);
            try
            {
                template.RequiresOffline = ContainsDynamicGraph(adapter.Root(graph));
                template.GraphKey = DefinitionKey(definition);
                if (template.GraphKey != null) template.PortableDefinition = LuaDataCodec.Copy(script, DynValue.NewTable(definition));
                template.Owner = owner;
                template.Registration = owner.Track(template);
                templates.Add(table, template);
                return DynValue.NewTable(table);
            }
            catch
            {
                template.Dispose();
                throw;
            }
        }

        private Template ResolveTemplate(DynValue value)
        {
            if (value.Type != DataType.Table || !templates.TryGetValue(value.Table, out var template) || template.Graph == null)
                throw new ScriptRuntimeException("Expected a live compiled behavior graph handle.");
            return template;
        }

        private DynValue Attach(EntityRecord entity, Template template, DynValue options, ResourceScope owner, bool replacing = false, Dictionary<string, object> restored = null)
        {
            if (disposed || owner.IsDisposed || !Application.isPlaying || !entity.Object.activeInHierarchy || instances.Count >= 256)
                throw new ScriptRuntimeException("Behavior attachment requires an active Play Mode entity and available capacity.");
            ExecutionPolicy.RequireAllocation(entity.Scope);
            var serverScope = network.BehaviorScope(entity.Object);
            if (serverScope != null && template.RequiresOffline) throw new ScriptRuntimeException("Authored graphs and native dynamic subgraphs are offline-only.");
            if ((entity.NetworkBound || NetworkAuthority.SessionActive) && serverScope == null) throw new ScriptRuntimeException("Server-owned ready AI character required.");
            if (serverScope == null) RequireOffline(entity);
            if (instances.ContainsKey(entity.Id) || (!replacing && replacements.ContainsKey(entity.Id)) || entity.Object.GetComponent<BehaviorGraphAgent>() != null || entity.Object.GetComponent<BehaviorSignalRelay>() != null)
                throw new ScriptRuntimeException("An entity already has a native BehaviorGraphAgent. Detach a Horizen agent and wait one frame before replacing it.");
            var start = true;
            var overrides = restored ?? new Dictionary<string, object>(StringComparer.Ordinal);
            if (!options.IsNil())
            {
                var config = Table(options);
                BehaviorCompiler.Keys(config, "start", "blackboard");
                if (!config.Get("start").IsNil()) start = Boolean(config.Get("start"));
                if (!config.Get("blackboard").IsNil())
                {
                    var initial = Table(config.Get("blackboard"));
                    if (initial.MetaTable != null) throw new ScriptRuntimeException("Expected plain blackboard overrides.");
                    foreach (var pair in initial.Pairs)
                    {
                        var name = String(pair.Key);
                        if (name == "Self" || !template.Graph.BlackboardReference.GetVariable(name, out BlackboardVariable variable) || template.Authored && adapter.IsShared(template.Graph.BlackboardReference, variable))
                            throw new ScriptRuntimeException("Unknown or read-only blackboard variable: " + name);
                        overrides.Add(name, values.Convert(variable.Type, pair.Value));
                    }
                }
            }
            var instance = new Instance(this, entity, serverScope) { Owner = owner, Authored = template.Authored, GraphKey = template.GraphKey, RequiresOffline = template.RequiresOffline, PortableDefinition = template.PortableDefinition };
            try
            {
                // A separate source avoids the native agent's Self override modifying the shared template.
                instance.Source = UnityEngine.Object.Instantiate(template.Graph);
                instance.Source.hideFlags = HideFlags.DontSave;
                instance.Signals = entity.Object.AddComponent<BehaviorSignalRelay>();
                instance.Signals.Initialize(characters);
                instance.Signals.Live = true;
                instance.Signals.ServerMode = serverScope != null;
                instance.Signals.Authority = () => instance.HasAuthority;
                instance.Signals.CleanupAuthority = () => network.CanCleanupBehavior(entity.Object);
                instance.Signals.LuaRegistry = lua;
                instance.Signals.TaskServices = taskServices;
                instance.Signals.Tactics = tactics;
                instance.Signals.TreeCommand = (node, operation) => TreeCommand(instance, node, operation);
                instance.Signals.LuaScope = entity.Scope.CreateChild("behavior-callbacks");
                instance.Signals.EntityHandle = entity.Handle;
                var host = entity.Object;
                if (serverScope != null)
                {
                    // Local graph host never becomes a NetworkObject or changes a spawned prefab layout.
                    host = new GameObject("Horizen Server AI " + entity.Id) { hideFlags = HideFlags.DontSave };
                    instance.Host = host;
                    host.AddComponent<BehaviorExecutionHost>().Relay = instance.Signals;
                }
                instance.Agent = host.AddComponent<BehaviorGraphAgent>();
                instance.Agent.enabled = false;
                if (serverScope != null && host.GetComponent<Unity.Netcode.NetworkObject>() != null) throw new InvalidOperationException("Native agent created an unexpected NetworkObject on its local host.");
                instance.Agent.Graph = instance.Source;
                instance.Agent.Init();
                instance.Runtime = instance.Agent.Graph;
                if (instance.Runtime == null || instance.Runtime == instance.Source || instance.Agent.BlackboardReference == null)
                    throw new InvalidOperationException("Native BehaviorGraphAgent did not initialize an independent graph.");
                var sourceRoot = adapter.Root(template.Graph);
                var runtimeRoot = adapter.Root(instance.Runtime);
                if (runtimeRoot == null || sourceRoot == runtimeRoot) throw new InvalidOperationException("Unity Behavior clone did not create independent nodes.");
                if (template.Authored) IndexAuthored(instance);
                else IndexNodes(instance, sourceRoot, runtimeRoot, "root", template.Paths);
                var blackboard = instance.Agent.BlackboardReference;
                instance.Signals.Blackboard = blackboard;
                foreach (var variable in template.Graph.BlackboardReference.Blackboard.Variables)
                {
                    if (!blackboard.GetVariable(variable.Name, out BlackboardVariable actual) || !template.Authored && actual == variable || actual.Type != variable.Type)
                        throw new InvalidOperationException("Native blackboard clone failed: " + variable.Name);
                }
                foreach (var node in instance.Nodes.Values)
                {
                    // Check linked operands on the built-in nodes that use blackboard references.
                    // Inline literals are deliberately unnamed; named variables must be the native instance's variable.
                    if (!template.Authored) ValidateVariableLinks(node, blackboard);
                }
                if (!blackboard.SetVariableValue("Self", entity.Object)) throw new InvalidOperationException("Missing native Self variable.");
                foreach (var pair in overrides) GetVariable(instance, pair.Key).ObjectValue = pair.Value;
                instance.Runtime.hideFlags = HideFlags.DontSave;
                instance.CaptureBaseline();
                instance.Handle = CreateHandle(instance);
                instances.Add(entity.Id, instance);
                instance.EntityRegistration = entity.Scope.Track(instance);
                if (owner != entity.Scope) instance.OwnerRegistration = owner.Track(instance);
                if (serverScope != null) instance.SessionRegistration = serverScope.Track(instance);
                if (start) instance.Start();
                return instance.Handle;
            }
            catch
            {
                instance.Dispose();
                throw;
            }
        }

        private void IndexNodes(Instance instance, Node source, Node runtime, string path, Dictionary<string, string> ids)
        {
            if (source.GetType() != runtime.GetType()) throw new InvalidOperationException("Native graph clone changed node type.");
            // 1.0.17's repeat count is internal and not a Unity-serialized field.
            if (runtime.GetType().FullName == "Unity.Behavior.RepeaterModifier") adapter.Write(runtime, "m_Repeats", adapter.Read(source, "m_Repeats"));
            if (ids.TryGetValue(path, out var id)) instance.Nodes.Add(id, runtime);
            var left = NativeBehaviorAdapter.Children(source).ToArray();
            var right = NativeBehaviorAdapter.Children(runtime).ToArray();
            if (left.Length != right.Length) throw new InvalidOperationException("Native graph clone changed topology.");
            for (var i = 0; i < left.Length; i++) IndexNodes(instance, left[i], right[i], path == "root" ? (i + 1).ToString() : path + "." + (i + 1), ids);
        }

        private void ValidateVariableLinks(Node node, BlackboardReference blackboard)
        {
            var names = node.GetType().Name switch
            {
                "SetVariableValueAction" => new[] { "Variable", "Value" },
                "WaitAction" => new[] { "SecondsToWait" },
                "WaitFramesAction" => new[] { "NumFrames" },
                "WaitRangeAction" => new[] { "Min", "Max" },
                "TimeOutModifier" or "CooldownModifier" => new[] { "Duration" },
                "LogMessageToConsoleAction" => new[] { "Message" },
                _ => Array.Empty<string>()
            };
            void Check(BlackboardVariable variable)
            {
                if (variable == null) throw new InvalidOperationException("Missing cloned native operand.");
                if (!string.IsNullOrEmpty(variable.Name) && (!blackboard.GetVariable(variable.Name, out BlackboardVariable linked) || !ReferenceEquals(linked, variable)))
                    throw new InvalidOperationException("Native blackboard operand was not linked: " + variable.Name);
            }
            foreach (var name in names) Check((BlackboardVariable)adapter.Read(node, name));
            if (node is ReactiveSelectorNode reactive) foreach (var guard in reactive.Guards) Check(guard);
            if (node is SwitchSubgraphNode selector) Check(selector.Selection);
            if (node.GetType().FullName == "Unity.Behavior.RunSubgraphDynamic")
                foreach (var binding in (List<DynamicBlackboardVariableOverride>)adapter.Read(node, "DynamicOverrides")) Check(binding.Variable);
            if (node is LuaActionNode luaAction) foreach (var argument in luaAction.Arguments) Check(argument);
            if (node is LuaModifierNode luaModifier) foreach (var argument in luaModifier.Arguments) Check(argument);
            if (node is LuaCompositeNode luaComposite) foreach (var argument in luaComposite.Arguments) Check(argument);
            if (node is CoreTaskNode task)
            {
                foreach (var argument in task.Arguments) Check(argument);
                if (task.Output != null) Check(task.Output);
                foreach (var output in task.Outputs) Check(output);
            }
            if (node is CoreComposite composite) foreach (var score in composite.Scores) Check(score);
            if (node is CoreDecorator modifier)
            {
                if (modifier.Left != null) Check(modifier.Left);
                if (modifier.Right != null) Check(modifier.Right);
                if (modifier.Count != null) Check(modifier.Count);
            }
            if (node.GetType().Name == "ConditionalGuardAction")
            {
                foreach (var condition in (List<Condition>)adapter.Read(node, "m_Conditions"))
                {
                    Check((BlackboardVariable)adapter.Read(condition, "Variable"));
                    Check((BlackboardVariable)adapter.Read(condition, "ComparisonValue"));
                }
            }
        }

        private static void RequireOffline(EntityRecord entity)
        {
            NetworkAuthority.RequireLocalHierarchy(entity.Object);
            if (NetworkAuthority.SessionActive) throw new ScriptRuntimeException("Local behavior agents cannot execute during a network session. Attach to an authorized server-owned network NPC instead.");
        }

        private static BlackboardVariable GetVariable(Instance instance, string name)
        {
            if (!instance.Agent.BlackboardReference.GetVariable(name, out BlackboardVariable variable)) throw new ScriptRuntimeException("Unknown blackboard variable: " + name);
            return variable;
        }

        private DynValue CreateHandle(Instance instance)
        {
            var table = new Table(script);
            void Method(string name, int min, int max, Func<CallbackArguments, DynValue> callback)
            {
                Bind(table, name, min + 1, max + 1, args =>
                {
                    if (args[0].Type != DataType.Table || args[0].Table != table || !instance.Alive)
                        throw new ScriptRuntimeException("Expected this live behavior agent handle.");
                    if (name == "start" || name == "stop" || name == "restart" || name == "set" || name == "signal" || name == "publish" || name == "setSubgraph" || name == "restoreCheckpoint" || name == "restoreNativeState" || name == "captureNativeState")
                        ExecutionPolicy.RequireMutation(instance.Signals.LuaScope);
                    return callback(args);
                });
            }
            Bind(table, "isAlive", 1, 1, args => DynValue.NewBoolean(args[0].Type == DataType.Table && args[0].Table == table && instance.Alive));
            Method("getEntity", 0, 0, args => instance.Entity.Handle);
            Method("setSubgraph", 2, 2, args => SetSubgraph(instance, String(args[1]), ResolveTemplate(args[2])));
            Method("checkpoint", 0, 1, args => CaptureCheckpoint(instance, args.Count == 2 ? args[1] : DynValue.Nil));
            Method("restoreCheckpoint", 1, 3, args => RestoreCheckpoint(instance, args[1], args.Count >= 3 && Boolean(args[2]), args.Count == 4 ? args[3] : DynValue.Nil));
            Method("captureNativeState", 0, 0, args => CaptureNativeState(instance));
            Method("restoreNativeState", 1, 1, args => RestoreNativeState(instance, args[1]));
            Method("start", 0, 0, args => { instance.Start(); return DynValue.Nil; });
            Method("signal", 1, 2, args =>
            {
                instance.RequireAuthority();
                var payload = args.Count == 2 ? string.Empty : (string)values.Convert(typeof(string), args[2]);
                return DynValue.NewBoolean(instance.Signals.Send(String(args[1]), payload));
            });
            Method("stop", 0, 0, args => { instance.Stop(); return DynValue.Nil; });
            Method("restart", 0, 0, args => { instance.Stop(); instance.Start(); return DynValue.Nil; });
            Method("isRunning", 0, 0, args => DynValue.NewBoolean(instance.Runtime.IsRunning && instance.HasAuthority));
            Method("getAuthority", 0, 0, args => DynValue.NewString(instance.ServerScope == null ? "offline" : "server"));
            Method("publish", 2, 2, args =>
            {
                instance.RequireAuthority();
                if (instance.ServerScope == null) throw new ScriptRuntimeException("Publication requires a server AI agent.");
                return network.SetBehaviorVariable(String(args[2]), values.Lua(GetVariable(instance, String(args[1])).ObjectValue));
            });
            Method("getStatus", 0, 0, args => DynValue.NewString(instance.Status));
            Method("getNodeStatus", 1, 1, args => instance.Nodes.TryGetValue(String(args[1]), out var node) ? DynValue.NewString(node.CurrentStatus.ToString()) : DynValue.Nil);
            Method("getNodes", 0, 0, args =>
            {
                var list = new Table(script);
                var i = 0;
                foreach (var pair in instance.Nodes)
                {
                    var item = new Table(script);
                    item.Set("id", DynValue.NewString(pair.Key));
                    item.Set("nativeType", DynValue.NewString(pair.Value.GetType().Name));
                    item.Set("status", DynValue.NewString(pair.Value.CurrentStatus.ToString()));
                    list.Set(++i, DynValue.NewTable(item));
                }
                return DynValue.NewTable(list);
            });
            Method("get", 1, 1, args =>
            {
                var variable = GetVariable(instance, String(args[1]));
                return values.Lua(variable.ObjectValue, variable.Type);
            });
            Method("set", 2, 2, args =>
            {
                instance.RequireAuthority();
                var name = String(args[1]);
                if (name == "Self") throw new ScriptRuntimeException("Self is read-only.");
                var variable = GetVariable(instance, name);
                if (instance.Authored && adapter.IsShared(instance.Agent.BlackboardReference, variable)) throw new ScriptRuntimeException("Shared authored variables cannot be overwritten through this handle.");
                variable.ObjectValue = values.Convert(variable.Type, args[2]);
                return DynValue.Nil;
            });
            Method("getBlackboard", 0, 0, args =>
            {
                var result = new Table(script);
                foreach (var variable in instance.Agent.BlackboardReference.Blackboard.Variables)
                {
                    var typeName = BehaviorValues.Name(variable.Type);
                    if (typeName == null) continue;
                    var entry = new Table(script);
                    entry.Set("type", DynValue.NewString(typeName));
                    entry.Set("value", values.Lua(variable.ObjectValue, variable.Type));
                    result.Set(variable.Name, DynValue.NewTable(entry));
                }
                return DynValue.NewTable(result);
            });
            Method("detach", 0, 0, args => { ExecutionPolicy.RequireOwnership(instance.Signals.LuaScope); instance.Dispose(); return DynValue.Nil; });
            return DynValue.NewTable(table);
        }

        /// <summary>Terminates an existing graph before logical possession accepts player input.</summary>
        private void EndForPossession(GameObject actor)
        {
            if (!entities.TryGetRegistered(actor, out var record)) return;
            if (replacements.TryGetValue(record.Id, out var replacement)) replacement.Dispose();
            if (instances.TryGetValue(record.Id, out var instance))
            {
                instance.Stop();
                instance.Dispose();
            }
        }

        /// <summary>Ticks the native graph only after validating current authority.</summary>
        internal void Poll()
        {
            PollGraphExtensions();
            tactics.Poll();
            taskServices.Poll();
            foreach (var instance in instances.Values.ToArray())
            {
                if (!instance.Alive) { instance.Dispose(); continue; }
                try
                {
                    if (instance.ServerScope != null && !instance.HasAuthority || instance.ServerScope == null && NetworkAuthority.SessionActive) { instance.Dispose(); continue; }
                    if (!instance.Entity.Object.activeInHierarchy || !instance.HasAuthority) instance.Stop();
                    else if (instance.Runtime.IsRunning) instance.Runtime.Tick();
                    instance.Observe();
                    if (!instance.Runtime.IsRunning) instance.Agent.enabled = false;
                }
                catch (Exception exception)
                {
                    log.Warning("Behavior execution failed: " + exception.Message);
                    instance.Dispose();
                }
            }
        }

        /// <summary>Schedules cross-graph lifecycle changes outside the native graph stack.</summary>
        private Node.Status TreeCommand(Instance source, CoreTaskNode node, string operation)
        {
            if (node.Deferred != null)
            {
                if (!node.Deferred.Done) return Node.Status.Running;
                if (node.Deferred.Result != Node.Status.Success || operation != "start" || !node.HasPoint) return node.Deferred.Result;
                if (Time.unscaledTime >= node.Deadline || node.Subject == null || !entities.TryGetRegistered(node.Subject, out var targetRecord) || !instances.TryGetValue(targetRecord.Id, out var waiting) || !waiting.Alive || !waiting.HasAuthority || waiting.ServerScope != source.ServerScope) return Node.Status.Failure;
                return waiting.Runtime.IsRunning ? Node.Status.Running : Node.Status.Success;
            }
            var target = taskServices.Record(node.Target(), source.ServerScope == null);
            if (!instances.TryGetValue(target.Id, out var destination) || !destination.Alive || !destination.HasAuthority || destination.ServerScope != source.ServerScope) return Node.Status.Failure;
            var wait = operation == "start" && node.Arg<bool>(1);
            var sync = operation == "start" && node.Arg<bool>(2);
            if (destination == source && wait) return Node.Status.Failure;
            node.Subject = target.Object;
            node.HasPoint = wait;
            node.Deadline = Time.unscaledTime + 60;
            return taskServices.Defer(node, () =>
            {
                if (!source.HasAuthority || !destination.Alive || !destination.HasAuthority || source.ServerScope != destination.ServerScope) return Node.Status.Failure;
                if (sync && destination != source)
                {
                    // Clone values through the typed boundary; do not alias mutable list storage.
                    var updates = new List<(BlackboardVariable Variable, object Value)>();
                    foreach (var variable in source.Agent.BlackboardReference.Blackboard.Variables)
                    {
                        if (variable.Name == "Self" || !Portable(variable.Type) || !destination.Agent.BlackboardReference.GetVariable(variable.Name, out BlackboardVariable other) || other.Type != variable.Type || destination.Authored && adapter.IsShared(destination.Agent.BlackboardReference, other)) continue;
                        updates.Add((other, values.Convert(other.Type, values.Lua(variable.ObjectValue, variable.Type))));
                    }
                    foreach (var update in updates) update.Variable.ObjectValue = update.Value;
                }
                if (operation == "stop" || operation == "restart") destination.Stop();
                if (operation == "start" || operation == "restart") destination.Start();
                return Node.Status.Success;
            });
        }

        private void Emit(Instance instance, string name, Table payload)
        {
            payload.Set("entity", instance.Entity.Handle);
            payload.Set("agent", instance.Handle);
            entities.Events.Emit("global:" + name, DynValue.NewTable(payload));
            entities.Events.Emit(instance.Entity.Id + ":" + name, DynValue.NewTable(payload));
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            network.BeforeControlAssigned = null;
            characters.BeforeLocalControllerChange = null;
            var failures = new List<Exception>();
            void Release(System.Action cleanup)
            {
                try { cleanup(); }
                catch (Exception exception) { failures.Add(exception); }
            }
            foreach (var replacement in replacements.Values.ToArray()) Release(replacement.Dispose);
            foreach (var instance in instances.Values.ToArray()) Release(instance.Dispose);
            foreach (var template in templates.Values.ToArray()) Release(template.Dispose);
            foreach (var subgraph in subgraphs.Values.ToArray()) Release(subgraph.Dispose);
            Release(DisposeGraphExtensions);
            Release(tactics.Dispose);
            Release(taskServices.Dispose);
            if (failures.Count != 0) throw new AggregateException("Behavior cleanup failed.", failures);
        }

        private sealed class Template : IDisposable
        {
            private readonly BehaviorService service;
            private readonly Table token;
            internal readonly Dictionary<string, string> Paths;
            internal BehaviorGraph Graph;
            internal bool RequiresOffline;
            internal bool Authored;
            internal BehaviorGraph NativeAsset;
            internal string GraphKey;
            internal DynValue PortableDefinition;
            internal ResourceScope.Registration Registration;
            internal ResourceScope Owner;
            internal Template(BehaviorService service, BehaviorGraph graph, Dictionary<string, string> paths, Table token)
            {
                this.service = service;
                this.token = token;
                Graph = graph;
                Paths = paths;
            }
            public void Dispose()
            {
                Registration?.Dispose();
                service.templates.Remove(token);
                NativeBehaviorAdapter.Destroy(Graph);
                Graph = null;
            }
        }

        private sealed class Instance : IDisposable
        {
            private readonly BehaviorService service;
            private readonly Dictionary<string, object> observed = new Dictionary<string, object>(StringComparer.Ordinal);
            private string previousStatus;
            private bool disposed;
            private bool started;
            internal bool Authored;
            internal bool RequiresOffline;
            internal string GraphKey;
            internal DynValue PortableDefinition;
            internal NativeStateSnapshot NativeSnapshot;
            internal readonly EntityRecord Entity;
            internal readonly ResourceScope ServerScope;
            internal ResourceScope Owner;
            internal GameObject Host;
            internal ResourceScope.Registration SessionRegistration;
            internal bool HasAuthority => !disposed && Entity.Alive && Entity.Object.activeInHierarchy && (ServerScope != null ? !ServerScope.IsDisposed && service.network.BehaviorScope(Entity.Object) == ServerScope : !NetworkAuthority.SessionActive && !NetworkAuthority.IsNetworked(Entity.Object) && !NetworkAuthority.IsRecipeSimulation(Entity.Object));
            internal void RequireAuthority() { if (!HasAuthority) throw new ScriptRuntimeException("Behavior authority is unavailable."); }
            internal readonly Dictionary<string, Node> Nodes = new Dictionary<string, Node>(StringComparer.Ordinal);
            internal BehaviorGraphAgent Agent;
            internal BehaviorSignalRelay Signals;
            internal BehaviorGraph Source;
            internal BehaviorGraph Runtime;
            internal DynValue Handle;
            internal ResourceScope.Registration EntityRegistration;
            internal ResourceScope.Registration OwnerRegistration;
            internal bool Alive => !disposed && Entity.Alive && Agent != null && Signals != null && Runtime != null && Agent.Graph == Runtime;
            internal string Status => !started ? "Stopped" : service.adapter.Root(Runtime).CurrentStatus.ToString();

            internal Instance(BehaviorService service, EntityRecord entity, ResourceScope serverScope)
            {
                this.service = service;
                Entity = entity;
                ServerScope = serverScope;
            }

            internal void Start()
            {
                RequireAuthority();
                if (!Entity.Object.activeInHierarchy) throw new ScriptRuntimeException("Activate the entity before starting behavior.");
                if (started && Runtime.IsRunning) return;
                // Native graph execution is explicitly ticked by the service after authority checks.
                Agent.enabled = false;
                try
                {
                    Runtime.Restart();
                    started = true;
                    if (!Runtime.IsRunning) Agent.enabled = false;
                }
                catch
                {
                    Agent.enabled = false;
                    throw;
                }
            }

            internal void Stop()
            {
                if (Agent == null) return;
                Agent.enabled = false;
                if (!started) { Signals?.Clear(); return; }
                started = false;
                try { Runtime.End(); }
                finally { Signals?.Clear(); }
            }

            internal void ResumeNative(bool wasStarted)
            {
                started = wasStarted;
                Agent.enabled = false;
                observed.Clear();
                CaptureBaseline();
            }

            internal void CaptureBaseline()
            {
                previousStatus = Status;
                foreach (var variable in Agent.BlackboardReference.Blackboard.Variables)
                    observed[variable.Name] = variable.ObjectValue;
            }

            internal void Observe()
            {
                var status = Status;
                if (status != previousStatus)
                {
                    var payload = new Table(service.script);
                    payload.Set("status", DynValue.NewString(status));
                    if (previousStatus != null) payload.Set("previous", DynValue.NewString(previousStatus));
                    previousStatus = status;
                    service.Emit(this, "behavior.statusChanged", payload);
                }
                foreach (var variable in Agent.BlackboardReference.Blackboard.Variables)
                {
                    var value = variable.ObjectValue;
                    if (BehaviorValues.Name(variable.Type) == null) continue;
                    if (observed.TryGetValue(variable.Name, out var old) && !Equals(old, value))
                    {
                        var payload = new Table(service.script);
                        payload.Set("name", DynValue.NewString(variable.Name));
                        payload.Set("previous", service.values.Lua(old, variable.Type));
                        payload.Set("value", service.values.Lua(value, variable.Type));
                        service.Emit(this, "behavior.blackboardChanged", payload);
                    }
                    observed[variable.Name] = value;
                }
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                EntityRegistration?.Dispose();
                OwnerRegistration?.Dispose();
                SessionRegistration?.Dispose();
                if (service.instances.TryGetValue(Entity.Id, out var current) && current == this) service.instances.Remove(Entity.Id);
                try
                {
                    if (Agent != null)
                    {
                        Agent.enabled = false;
                        try
                        {
                            if (Runtime != null) Runtime.End();
                            if (Agent.Graph == Runtime || Agent.Graph == Source) Agent.Graph = null;
                        }
                        finally { NativeBehaviorAdapter.Destroy(Agent); }
                    }
                }
                catch (Exception exception) { service.log.Error("Behavior cleanup: " + exception); }
                finally
                {
                    if (Signals != null)
                    {
                        Signals.Live = false;
                        try { Signals.LuaScope?.Dispose(); }
                        catch (Exception exception) { service.log.Warning("Behavior callback cleanup: " + exception.Message); }
                        Signals.Clear();
                        NativeBehaviorAdapter.Destroy(Signals);
                    }
                    NativeSnapshot = null;
                    // The native agent owns the runtime instance and returns it to Unity Behavior’s pool.
                    NativeBehaviorAdapter.Destroy(Source);
                    NativeBehaviorAdapter.Destroy(Host);
                    Runtime = null;
                    Source = null;
                    Agent = null;
                    Nodes.Clear();
                    observed.Clear();
                }
            }
        }
    }
}
