using System;
using System.Collections.Generic;
using System.Linq;
using MoonSharp.Interpreter;
using Horizen.Gameplay.Behaviors.Tasks;
using Horizen.Gameplay.Behaviors.Graphs;
using Horizen.Gameplay.Behaviors.Lua;
using Unity.Behavior;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay.Behaviors
{
    /// <summary>Validates a Lua tree and compiles native Unity Behavior nodes and linked blackboard references.</summary>
    internal sealed class BehaviorCompiler
    {
        private const string Namespace = "Unity.Behavior.";
        internal static readonly IReadOnlyDictionary<string, string> Types = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["sequence"] = Namespace + "SequenceComposite", ["selector"] = Namespace + "SelectorComposite",
            ["parallelAll"] = Namespace + "ParallelAllComposite", ["parallelAny"] = Namespace + "ParallelAnyComposite",
            ["parallelAnySuccess"] = Namespace + "ParallelAnySuccess", ["random"] = Namespace + "RandomComposite",
            ["inverter"] = Namespace + "InverterModifier", ["succeeder"] = Namespace + "SucceederModifier",
            ["repeat"] = Namespace + "RepeaterModifier", ["timeout"] = Namespace + "TimeOutModifier",
            ["cooldown"] = Namespace + "CooldownModifier", ["wait"] = Namespace + "WaitAction",
            ["waitFrames"] = "WaitFramesAction", ["waitRange"] = Namespace + "WaitRangeAction",
            ["set"] = Namespace + "SetVariableValueAction", ["condition"] = Namespace + "ConditionalGuardAction",
            ["log"] = Namespace + "LogMessageToConsoleAction", ["success"] = Namespace + "WaitAction",
            ["failure"] = Namespace + "InverterModifier"
        };
        internal static IEnumerable<string> AllTypes => Types.Keys.Concat(CoreFlowTypes).Concat(CoreTaskCatalog.Names).Concat(CoreAliases.Keys).Concat(new[] { "nativeSubgraph", "reactiveSelector", "reactiveSequence", "switchSubgraph" });
        private static readonly HashSet<string> CoreFlowTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "parallel", "randomSequence", "randomSelector", "prioritySelector", "utilitySelector",
            "returnFailure", "repeater", "untilFailure", "untilSuccess", "conditionalEvaluator", "taskGuard", "stackedConditional", "selectorEvaluator", "interrupt"
        };
        private static readonly Dictionary<string, string> CoreAliases = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Composites/Sequence"] = "sequence", ["Composites/Selector"] = "selector",
            ["Composites/Parallel"] = "parallel", ["Composites/ParallelComplete"] = "parallelAny",
            ["Composites/ParallelSelector"] = "parallelAnySuccess", ["Composites/RandomSequence"] = "randomSequence",
            ["Composites/RandomSelector"] = "randomSelector", ["Composites/PrioritySelector"] = "prioritySelector",
            ["Composites/UtilitySelector"] = "utilitySelector", ["Decorators/ConditionalEvaluator"] = "conditionalEvaluator",
            ["Decorators/Inverter"] = "inverter", ["Decorators/ReturnSuccess"] = "succeeder",
            ["Decorators/ReturnFailure"] = "returnFailure", ["Decorators/Repeater"] = "repeater",
            ["Decorators/UntilFailure"] = "untilFailure", ["Decorators/UntilSuccess"] = "untilSuccess",
            ["Decorators/Cooldown"] = "cooldown", ["Decorators/TaskGuard"] = "taskGuard",
            ["Actions/BehaviorTreeReference"] = "subgraph", ["Composites/SelectorEvaluator"] = "selectorEvaluator", ["Decorators/Interrupt"] = "interrupt",
            ["Actions/StackedAction"] = "sequence", ["Conditionals/StackedConditional"] = "stackedConditional", ["Actions/Log"] = "log", ["Actions/Wait"] = "wait"
        };
        /// <summary>Describes the top-level fields accepted by native flow nodes and their legacy aliases.</summary>
        internal static DynValue DescribeFlow(Script script, string name)
        {
            var kind = CoreAliases.TryGetValue(name, out var alias) ? alias : name;
            if (!Types.ContainsKey(kind) && !CoreFlowTypes.Contains(kind) && kind != "nativeSubgraph" && kind != "reactiveSelector" && kind != "reactiveSequence" && kind != "switchSubgraph" && kind != "subgraph")
                return DynValue.Nil;
            var result = new Table(script);
            var fields = new Table(script);
            void Field(string key, string type, bool required = true)
            {
                var descriptor = new Table(script);
                descriptor.Set("type", DynValue.NewString(type));
                descriptor.Set("required", DynValue.NewBoolean(required));
                fields.Set(key, DynValue.NewTable(descriptor));
            }
            Field("type", "string");
            Field("id", "string", false);
            switch (kind)
            {
                case "sequence": case "selector": case "parallelAll": case "parallelAny": case "parallelAnySuccess":
                case "random": case "parallel": case "selectorEvaluator":
                    Field("children", "nodeList"); break;
                case "randomSequence": case "randomSelector":
                    Field("children", "nodeList"); Field("seed", "integer", false); break;
                case "prioritySelector": case "utilitySelector":
                    Field("children", "nodeList"); Field("scores", "numberOperandList"); break;
                case "stackedConditional":
                    Field("children", "nodeList"); Field("comparison", "all|any"); break;
                case "reactiveSelector":
                    Field("children", "nodeList"); Field("guards", "guardExpressionList"); Field("abort", "none|self|lowerPriority|both", false); Field("branchAborts", "abortModeList", false); break;
                case "reactiveSequence":
                    Field("children", "nodeList"); Field("guards", "guardExpressionList"); Field("abort", "none|self", false); break;
                case "switchSubgraph": Field("selection", "integerOperand"); Field("children", "nodeList"); break;
                case "inverter": case "succeeder": case "returnFailure": case "untilFailure": case "untilSuccess":
                    Field("child", "node"); break;
                case "repeat":
                    Field("child", "node"); Field("count", "integer", false); break;
                case "repeater":
                    Field("child", "node"); Field("count", "integerOperand", false); Field("endOnFailure", "boolean", false); break;
                case "timeout": case "cooldown":
                    Field("child", "node"); Field("seconds", "numberOperand"); break;
                case "taskGuard":
                    Field("child", "node"); Field("key", "string"); Field("maxAccess", "integer", false); Field("wait", "boolean", false); break;
                case "interrupt":
                    Field("child", "node"); Field("key", "string"); break;
                case "conditionalEvaluator":
                    Field("child", "node"); Field("variable", "blackboardName"); Field("operator", "eq|ne|gt|lt|ge|le"); Field("value", "variableTypedOperand"); Field("reevaluate", "boolean", false); break;
                case "wait": Field("seconds", "numberOperand"); break;
                case "waitFrames": Field("frames", "integerOperand"); break;
                case "waitRange": Field("min", "numberOperand"); Field("max", "numberOperand"); break;
                case "set": Field("variable", "blackboardName"); Field("value", "variableTypedOperand"); break;
                case "condition": Field("variable", "blackboardName"); Field("operator", "eq|ne|gt|lt|ge|le"); Field("value", "variableTypedOperand"); break;
                case "log": Field("message", "stringOperand"); break;
                case "subgraph": Field("root", "node", false); Field("name", "registeredSubgraphName", false); result.Set("exclusiveFields", DynValue.NewString("root|name")); break;
                case "nativeSubgraph": Field("bindings", "blackboardNameMap", false); result.Set("offlineOnly", DynValue.True); break;
                case "success": case "failure": break;
                default: throw new InvalidOperationException("Missing flow schema: " + kind);
            }
            result.Set("kind", DynValue.NewString("flow"));
            result.Set("canonical", DynValue.NewString(kind));
            result.Set("fields", DynValue.NewTable(fields));
            result.Set("args", DynValue.NewTable(new Table(script)));
            return DynValue.NewTable(result);
        }

        private readonly NativeBehaviorAdapter adapter;
        private readonly BehaviorValues values;
        private readonly LuaBehaviorRegistry lua;
        private readonly Func<string, Table> subgraphResolver;
        private readonly HashSet<string> activeSubgraphs = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, BlackboardVariable> variables = new Dictionary<string, BlackboardVariable>(StringComparer.Ordinal);
        private readonly HashSet<Table> visited = new HashSet<Table>();
        private readonly HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> nodeIds = new Dictionary<string, string>(StringComparer.Ordinal);
        private object module;
        private int count;
        private int predicateCount;

        internal BehaviorCompiler(NativeBehaviorAdapter adapter, BehaviorValues values, LuaBehaviorRegistry lua = null, Func<string, Table> subgraphResolver = null)
        {
            this.adapter = adapter;
            this.values = values;
            this.lua = lua;
            this.subgraphResolver = subgraphResolver;
        }

        internal BehaviorGraph Compile(Table definition, out Dictionary<string, string> paths)
        {
            Keys(definition, "name", "blackboard", "root", "repeat");
            var name = definition.Get("name").IsNil() ? "Lua Behavior" : String(definition.Get("name"));
            var graph = adapter.CreateGraph(name, out module, out var blackboard);
            try
            {
                variables.Add("Self", blackboard.Blackboard.Variables[0]);
                if (!definition.Get("blackboard").IsNil())
                {
                    var declarations = Table(definition.Get("blackboard"));
                    if (declarations.MetaTable != null) throw new ScriptRuntimeException("Expected plain blackboard declarations.");
                    foreach (var pair in declarations.Pairs)
                    {
                        var key = String(pair.Key);
                        if (variables.Count >= 129 || variables.ContainsKey(key)) throw new ScriptRuntimeException("Duplicate/reserved variable or blackboard limit exceeded.");
                        var spec = Table(pair.Value);
                        Keys(spec, "type", "value");
                        var variable = values.Variable(BehaviorValues.TypeFor(String(spec.Get("type"))), spec.Get("value"));
                        variable.Name = key;
                        adapter.AssignId(variable, "GUID");
                        variables.Add(key, variable);
                        blackboard.Blackboard.Variables.Add(variable);
                    }
                }
                var root = adapter.CreateNode(Namespace + "Start", module);
                adapter.Write(root, "Repeat", !definition.Get("repeat").IsNil() && Boolean(definition.Get("repeat")));
                adapter.Connect(root, Build(Table(definition.Get("root")), "1", 1));
                adapter.Write(module, "Root", root);
                paths = new Dictionary<string, string>(nodeIds, StringComparer.Ordinal);
                return graph;
            }
            catch
            {
                NativeBehaviorAdapter.Destroy(graph);
                throw;
            }
        }

        private Node Build(Table spec, string path, int depth)
        {
            if (++count > 256 || depth > 24 || !visited.Add(spec)) throw new ScriptRuntimeException("Graph exceeds node/depth limits or contains a cycle/shared node table.");
            var kind = String(spec.Get("type"));
            if (CoreAliases.TryGetValue(kind, out var alias)) kind = alias;
            var id = spec.Get("id").IsNil() ? path : String(spec.Get("id"));
            if (!ids.Add(id)) throw new ScriptRuntimeException("Duplicate node ID: " + id);
            nodeIds.Add(path, id);
            if (lua != null && lua.TryGet(kind, out var custom)) return BuildLua(spec, custom, path, depth);
            if (kind == "subgraph")
            {
                Keys(spec, "type", "id", "root", "name");
                var wrapper = adapter.CreateNode(Namespace + "SequenceComposite", module);
                if (spec.Get("name").IsNil()) adapter.Connect(wrapper, Build(Table(spec.Get("root")), path + ".1", depth + 1));
                else
                {
                    var name = String(spec.Get("name"));
                    if (!spec.Get("root").IsNil() || subgraphResolver == null || !activeSubgraphs.Add(name)) throw new ScriptRuntimeException("Invalid or recursive subgraph reference.");
                    try { adapter.Connect(wrapper, Build(subgraphResolver(name), path + ".1", depth + 1)); }
                    finally { activeSubgraphs.Remove(name); }
                }
                return wrapper;
            }
            if (kind == "nativeSubgraph")
            {
                Keys(spec, "type", "id", "bindings");
                var dynamicNode = adapter.CreateNode(Namespace + "RunSubgraphDynamic", module);
                adapter.Write(dynamicNode, "SubgraphVariable", new BlackboardVariable<BehaviorGraph>());
                var bindings = new List<DynamicBlackboardVariableOverride>();
                if (!spec.Get("bindings").IsNil())
                {
                    var names = Table(spec.Get("bindings"));
                    if (names.MetaTable != null || names.Pairs.Count() > 32) throw new ScriptRuntimeException("Expected at most 32 plain subgraph bindings.");
                    foreach (var pair in names.Pairs)
                    {
                        var childName = String(pair.Key);
                        var parent = Variable(String(pair.Value));
                        if (childName == "Self" || parent.Name == "Self") throw new ScriptRuntimeException("Self is reserved for the native graph owner.");
                        bindings.Add(new DynamicBlackboardVariableOverride { Name = childName, Variable = parent });
                    }
                }
                adapter.Write(dynamicNode, "DynamicOverrides", bindings);
                return dynamicNode;
            }
            if (kind == "reactiveSelector" || kind == "reactiveSequence")
            {
                Keys(spec, kind == "reactiveSequence" ? new[] { "type", "id", "children", "guards", "abort" } : new[] { "type", "id", "children", "guards", "abort", "branchAborts" });
                var children = Table(spec.Get("children"));
                var guards = Table(spec.Get("guards"));
                if (children.MetaTable != null || guards.MetaTable != null || children.Length < 1 || children.Length > 64 || children.Pairs.Count() != children.Length || guards.Length != children.Length || guards.Pairs.Count() != guards.Length) throw new ScriptRuntimeException("Expected one guard per child (1–64).");
                var sequence = kind == "reactiveSequence";
                var mode = spec.Get("abort").IsNil() ? (sequence ? "self" : "both") : String(spec.Get("abort"));
                if (sequence && mode != "none" && mode != "self") throw new ScriptRuntimeException("Reactive sequences support none or self aborts.");
                if (mode != "none" && mode != "self" && mode != "lowerPriority" && mode != "both") throw new ScriptRuntimeException("Unknown conditional abort mode.");
                var selector = new ReactiveSelectorNode { AbortMode = mode, Sequence = sequence };
                if (!spec.Get("branchAborts").IsNil())
                {
                    var modes = Table(spec.Get("branchAborts"));
                    if (modes.MetaTable != null || modes.Length != children.Length || modes.Pairs.Count() != modes.Length) throw new ScriptRuntimeException("Expected one abort mode per selector branch.");
                    for (var i = 1; i <= modes.Length; i++)
                    {
                        var branch = String(modes.Get(i));
                        if (branch != "none" && branch != "self" && branch != "lowerPriority" && branch != "both") throw new ScriptRuntimeException("Unknown branch abort mode.");
                        selector.BranchAborts.Add(branch);
                    }
                }
                adapter.InitializeNode(selector, module);
                for (var i = 1; i <= children.Length; i++)
                {
                    var tokens = new List<string>();
                    BuildGuard(selector, guards.Get(i), tokens, 0);
                    selector.GuardPrograms.Add(string.Join(" ", tokens));
                    adapter.Connect(selector, Build(Table(children.Get(i)), path + "." + i, depth + 1));
                }
                return selector;
            }
            if (kind == "switchSubgraph")
            {
                Keys(spec, "type", "id", "selection", "children");
                var children = Table(spec.Get("children"));
                if (children.MetaTable != null || children.Length < 1 || children.Length > 16 || children.Pairs.Count() != children.Length) throw new ScriptRuntimeException("Expected 1–16 contiguous subgraphs.");
                var selection = Operand(spec.Get("selection"), typeof(int));
                var switcher = new SwitchSubgraphNode { Selection = selection };
                adapter.InitializeNode(switcher, module);
                for (var i = 1; i <= children.Length; i++) adapter.Connect(switcher, Build(Table(children.Get(i)), path + "." + i, depth + 1));
                return switcher;
            }
            if (CoreFlowTypes.Contains(kind)) return BuildCoreFlow(spec, kind, path, depth);
            if (!Types.TryGetValue(kind, out var native)) return BuildCoreTask(spec, kind);
            var node = adapter.CreateNode(native, module);
            switch (kind)
            {
                case "sequence": case "selector": case "parallelAll": case "parallelAny": case "parallelAnySuccess": case "random":
                    Keys(spec, "type", "id", "children");
                    var children = Table(spec.Get("children"));
                    if (children.MetaTable != null || children.Length < 1 || children.Length > 64 || children.Pairs.Count() != children.Length) throw new ScriptRuntimeException("Expected 1–64 contiguous child nodes.");
                    for (var i = 1; i <= children.Length; i++) adapter.Connect(node, Build(Table(children.Get(i)), path + "." + i, depth + 1));
                    break;
                case "inverter": case "succeeder":
                    Keys(spec, "type", "id", "child");
                    adapter.Connect(node, Build(Table(spec.Get("child")), path + ".1", depth + 1));
                    break;
                case "repeat":
                    Keys(spec, "type", "id", "child", "count");
                    adapter.Write(node, "m_Repeats", spec.Get("count").IsNil() ? 0 : BehaviorValues.Integer(spec.Get("count"), 0, 100000));
                    adapter.Connect(node, Build(Table(spec.Get("child")), path + ".1", depth + 1));
                    break;
                case "timeout": case "cooldown":
                    Keys(spec, "type", "id", "child", "seconds");
                    adapter.Write(node, "Duration", Operand(spec.Get("seconds"), typeof(float), true));
                    adapter.Connect(node, Build(Table(spec.Get("child")), path + ".1", depth + 1));
                    break;
                case "wait":
                    Keys(spec, "type", "id", "seconds");
                    adapter.Write(node, "SecondsToWait", Operand(spec.Get("seconds"), typeof(float), true));
                    break;
                case "waitFrames":
                    Keys(spec, "type", "id", "frames");
                    adapter.Write(node, "NumFrames", Operand(spec.Get("frames"), typeof(int), true));
                    break;
                case "waitRange":
                    Keys(spec, "type", "id", "min", "max");
                    var min = Operand(spec.Get("min"), typeof(float), true);
                    var max = Operand(spec.Get("max"), typeof(float), true);
                    if ((float)min.ObjectValue > (float)max.ObjectValue) throw new ScriptRuntimeException("Wait range minimum exceeds maximum.");
                    adapter.Write(node, "Min", min);
                    adapter.Write(node, "Max", max);
                    break;
                case "set":
                    Keys(spec, "type", "id", "variable", "value");
                    var target = Variable(String(spec.Get("variable")));
                    if (target.Name == "Self") throw new ScriptRuntimeException("Self is read-only.");
                    adapter.Write(node, "Variable", target);
                    adapter.Write(node, "Value", Operand(spec.Get("value"), target.Type));
                    break;
                case "condition":
                    Keys(spec, "type", "id", "variable", "operator", "value");
                    var left = Variable(String(spec.Get("variable")));
                    var op = String(spec.Get("operator")) switch
                    {
                        "eq" => ConditionOperator.Equal, "ne" => ConditionOperator.NotEqual,
                        "gt" => ConditionOperator.Greater, "lt" => ConditionOperator.Lower,
                        "ge" => ConditionOperator.GreaterOrEqual, "le" => ConditionOperator.LowerOrEqual,
                        _ => throw new ScriptRuntimeException("Unknown comparison operator.")
                    };
                    if (op != ConditionOperator.Equal && op != ConditionOperator.NotEqual && left.Type != typeof(float) && left.Type != typeof(int)) throw new ScriptRuntimeException("Ordering requires numeric variables.");
                    var condition = (Condition)adapter.Create(Namespace + "VariableComparisonCondition");
                    adapter.Write(condition, "Graph", module);
                    adapter.Write(condition, "Variable", left);
                    adapter.Write(condition, "Operator", new BlackboardVariable<ConditionOperator>(op));
                    adapter.Write(condition, "ComparisonValue", Operand(spec.Get("value"), left.Type));
                    adapter.Write(node, "m_Conditions", new List<Condition> { condition });
                    adapter.Write(node, "m_RequiresAllConditions", true);
                    break;
                case "log":
                    Keys(spec, "type", "id", "message");
                    adapter.Write(node, "Message", Operand(spec.Get("message"), typeof(string)));
                    break;
                case "success": case "failure":
                    Keys(spec, "type", "id");
                    var wait = kind == "success" ? node : adapter.CreateNode(Namespace + "WaitAction", module);
                    adapter.Write(wait, "SecondsToWait", new BlackboardVariable<float>(0));
                    if (kind == "failure") adapter.Connect(node, wait);
                    break;
            }
            return node;
        }

        /// <summary>Compiles a typed leaf operation into an actual Unity Behavior Action.</summary>
        private Node BuildLua(Table spec, LuaBehaviorRegistry.Definition definition, string path, int depth)
        {
            var kind = definition.Kind;
            Keys(spec, kind == "composite" ? new[] { "type", "id", "args", "children" } : kind == "modifier" ? new[] { "type", "id", "args", "child" } : kind == "event" ? new[] { "type", "id", "args", "event" } : new[] { "type", "id", "args" });
            var args = spec.Get("args").IsNil() ? null : Table(spec.Get("args"));
            if (args != null) Keys(args, definition.Arguments.Keys.ToArray());
            var operands = new List<BlackboardVariable>();
            foreach (var pair in definition.Arguments)
            {
                var value = args?.Get(pair.Key) ?? DynValue.Nil;
                operands.Add(pair.Key == "target" && value.IsNil() && pair.Value == typeof(UnityEngine.GameObject) ? Variable("Self") : Operand(value, pair.Value));
            }
            Node node;
            if (kind == "composite")
            {
                var composite = new LuaCompositeNode { Key = definition.Key, Arguments = operands };
                adapter.InitializeNode(composite, module);
                var children = Table(spec.Get("children"));
                if (children.MetaTable != null || children.Length < 1 || children.Length > 64 || children.Pairs.Count() != children.Length) throw new ScriptRuntimeException("Expected 1–64 contiguous children.");
                for (var i = 1; i <= children.Length; i++) adapter.Connect(composite, Build(Table(children.Get(i)), path + "." + i, depth + 1));
                return composite;
            }
            if (kind == "modifier")
            {
                node = new LuaModifierNode { Key = definition.Key, Arguments = operands };
                adapter.InitializeNode(node, module);
                adapter.Connect(node, Build(Table(spec.Get("child")), path + ".1", depth + 1));
                return node;
            }
            var eventName = kind == "event" ? String(spec.Get("event")) : null;
            if (kind == "event" && (string.IsNullOrWhiteSpace(eventName) || eventName.Length > 512)) throw new ScriptRuntimeException("Invalid event name.");
            node = new LuaActionNode { Key = definition.Key, Kind = kind, Arguments = operands, EventName = eventName };
            return adapter.InitializeNode(node, module);
        }

        private Node BuildCoreTask(Table spec, string kind)
        {
            var descriptor = CoreTaskCatalog.Get(kind);
            var typedValue = descriptor.Result == typeof(object) || descriptor.Arguments.Any(argument => argument.Type == typeof(object));
            var components = kind == "Unity/Vector2/GetXY" ? new[] { "x", "y" } : kind == "Unity/Vector3/GetXYZ" ? new[] { "x", "y", "z" } : null;
            Keys(spec, typedValue ? new[] { "type", "id", "args", "output", "valueType" } : components != null ? new[] { "type", "id", "args", "outputs" } : new[] { "type", "id", "args", "output" });
            var valueType = typedValue ? BehaviorValues.TypeFor(String(spec.Get("valueType"))) : null;
            if (typedValue && (valueType == typeof(UnityEngine.Object) || valueType == typeof(List<UnityEngine.Object>) || valueType == typeof(List<UnityEngine.GameObject>) || valueType == typeof(List<UnityEngine.Transform>) || valueType == typeof(UnityEngine.Transform) || valueType == typeof(UnityEngine.GameObject)))
                throw new ScriptRuntimeException("Reflection adapters support scalar and value-type data only.");
            var args = spec.Get("args").IsNil() ? null : Table(spec.Get("args"));
            if (args != null) Keys(args, descriptor.Arguments.Select(a => a.Name).ToArray());
            if (kind.Contains("/Reflection/") && kind.EndsWith("PropertyValue", StringComparison.Ordinal))
            {
                var member = args?.Get("member") ?? DynValue.Nil;
                if (member.Type != DataType.String || CoreTaskCatalog.MemberType(member.String) != valueType || kind == "Actions/Reflection/SetPropertyValue" && !CoreTaskCatalog.MemberWritable(member.String)) throw new ScriptRuntimeException("Property must name a registered member of the declared valueType.");
            }
            if (kind == "Actions/Reflection/InvokeMethod" && (args == null || args.Get("member").Type != DataType.String || !CoreTaskCatalog.MethodNames.Contains(args.Get("member").String))) throw new ScriptRuntimeException("Method must name a registered zero-argument method.");
            var node = new CoreTaskNode { Operation = kind };
            foreach (var argument in descriptor.Arguments)
            {
                var value = args?.Get(argument.Name) ?? DynValue.Nil;
                if (argument.Name == "target" && value.IsNil() && argument.Type == typeof(UnityEngine.GameObject)) node.Arguments.Add(Variable("Self"));
                else node.Arguments.Add(Operand(value, argument.Type == typeof(object) ? valueType : argument.Type));
            }
            if (descriptor.Result != null)
            {
                node.Output = Variable(String(spec.Get("output")));
                if (node.Output.Name == "Self" || node.Output.Type != (descriptor.Result == typeof(object) ? valueType : descriptor.Result)) throw new ScriptRuntimeException("Task output is read-only or has the wrong type.");
            }
            else if (!spec.Get("output").IsNil()) throw new ScriptRuntimeException("This task has no output.");
            if (components != null)
            {
                var output = Table(spec.Get("outputs"));
                Keys(output, components);
                foreach (var component in components)
                {
                    var variable = Variable(String(output.Get(component)));
                    if (variable.Type != typeof(float) || variable.Name == "Self" || node.Outputs.Contains(variable)) throw new ScriptRuntimeException("Vector extraction requires distinct number outputs.");
                    node.Outputs.Add(variable);
                }
            }
            return adapter.InitializeNode(node, module);
        }

        private Node BuildCoreFlow(Table spec, string kind, string path, int depth)
        {
            if (kind == "stackedConditional")
            {
                Keys(spec, "type", "id", "children", "comparison");
                var comparison = String(spec.Get("comparison"));
                if (comparison != "all" && comparison != "any") throw new ScriptRuntimeException("Stacked conditional comparison must be all or any.");
                var composite = adapter.CreateNode(Namespace + (comparison == "all" ? "SequenceComposite" : "SelectorComposite"), module);
                var conditions = Table(spec.Get("children"));
                if (conditions.MetaTable != null || conditions.Length < 1 || conditions.Length > 64 || conditions.Pairs.Count() != conditions.Length) throw new ScriptRuntimeException("Expected 1–64 contiguous conditions.");
                for (var i = 1; i <= conditions.Length; i++) adapter.Connect(composite, Build(Table(conditions.Get(i)), path + "." + i, depth + 1));
                return composite;
            }
            if (kind == "selectorEvaluator" || kind == "parallel" || kind == "randomSequence" || kind == "randomSelector" || kind == "prioritySelector" || kind == "utilitySelector")
            {
                var scored = kind == "prioritySelector" || kind == "utilitySelector";
                var randomized = kind == "randomSequence" || kind == "randomSelector";
                Keys(spec, scored ? new[] { "type", "id", "children", "scores" } : randomized ? new[] { "type", "id", "children", "seed" } : new[] { "type", "id", "children" });
                var node = new CoreComposite { Mode = kind, UseSeed = randomized && !spec.Get("seed").IsNil() };
                if (node.UseSeed) node.Seed = BehaviorValues.Integer(spec.Get("seed"));
                adapter.InitializeNode(node, module);
                var children = Table(spec.Get("children"));
                if (children.MetaTable != null || children.Length < 1 || children.Length > 64 || children.Pairs.Count() != children.Length) throw new ScriptRuntimeException("Expected 1–64 contiguous children.");
                if (scored)
                {
                    var scores = Table(spec.Get("scores"));
                    if (scores.MetaTable != null || scores.Length != children.Length || scores.Pairs.Count() != scores.Length) throw new ScriptRuntimeException("A score is required for each child.");
                    for (var i = 1; i <= scores.Length; i++) node.Scores.Add(Operand(scores.Get(i), typeof(float)));
                }
                for (var i = 1; i <= children.Length; i++) adapter.Connect(node, Build(Table(children.Get(i)), path + "." + i, depth + 1));
                return node;
            }
            var modifier = new CoreDecorator { Mode = kind };
            adapter.InitializeNode(modifier, module);
            if (kind == "repeater")
            {
                Keys(spec, "type", "id", "child", "count", "endOnFailure");
                modifier.Count = Operand(spec.Get("count").IsNil() ? DynValue.NewNumber(1) : spec.Get("count"), typeof(int), true);
                modifier.EndOnFailure = !spec.Get("endOnFailure").IsNil() && Boolean(spec.Get("endOnFailure"));
            }
            else if (kind == "interrupt")
            {
                Keys(spec, "type", "id", "child", "key");
                modifier.GuardKey = String(spec.Get("key"));
                if (string.IsNullOrWhiteSpace(modifier.GuardKey) || modifier.GuardKey.Length > 96) throw new ScriptRuntimeException("Invalid interruption key.");
            }
            else if (kind == "taskGuard")
            {
                Keys(spec, "type", "id", "child", "key", "maxAccess", "wait");
                modifier.GuardKey = String(spec.Get("key"));
                modifier.MaximumAccess = spec.Get("maxAccess").IsNil() ? 1 : BehaviorValues.Integer(spec.Get("maxAccess"), 1, 256);
                modifier.WaitForAccess = spec.Get("wait").IsNil() || Boolean(spec.Get("wait"));
            }
            else if (kind == "conditionalEvaluator")
            {
                Keys(spec, "type", "id", "child", "variable", "operator", "value", "reevaluate");
                modifier.Left = Variable(String(spec.Get("variable")));
                modifier.Right = Operand(spec.Get("value"), modifier.Left.Type);
                modifier.Operator = CoreTaskCatalog.ParseOperator(String(spec.Get("operator")));
                if (modifier.Operator != ConditionOperator.Equal && modifier.Operator != ConditionOperator.NotEqual && modifier.Left.Type != typeof(float) && modifier.Left.Type != typeof(int)) throw new ScriptRuntimeException("Ordering requires numeric variables.");
                modifier.Reevaluate = !spec.Get("reevaluate").IsNil() && Boolean(spec.Get("reevaluate"));
            }
            else Keys(spec, "type", "id", "child");
            adapter.Connect(modifier, Build(Table(spec.Get("child")), path + ".1", depth + 1));
            return modifier;
        }

        /// <summary>Compiles side-effect-free guard expressions into bounded postfix native operands.</summary>
        private void BuildGuard(ReactiveSelectorNode selector, DynValue value, List<string> tokens, int depth)
        {
            if (depth > 8 || selector.Guards.Count >= 256 || tokens.Count >= 255) throw new ScriptRuntimeException("Guard expression limit exceeded.");
            int Add(BlackboardVariable variable)
            {
                if (selector.Guards.Count >= 256) throw new ScriptRuntimeException("Guard operand limit exceeded.");
                var index = selector.Guards.Count;
                selector.Guards.Add(variable);
                return index;
            }
            if (value.Type == DataType.Table && value.Table.Get("var").IsNil())
            {
                var spec = Table(value);
                if (!spec.Get("all").IsNil() || !spec.Get("any").IsNil())
                {
                    var key = spec.Get("all").IsNil() ? "any" : "all";
                    Keys(spec, key);
                    var children = Table(spec.Get(key));
                    if (children.MetaTable != null || children.Length < 1 || children.Length > 16 || children.Pairs.Count() != children.Length) throw new ScriptRuntimeException("Expected 1–16 guard expressions.");
                    for (var i = 1; i <= children.Length; i++)
                    {
                        BuildGuard(selector, children.Get(i), tokens, depth + 1);
                        if (i > 1) tokens.Add(key == "all" ? "and" : "or");
                    }
                    return;
                }
                if (!spec.Get("not").IsNil())
                {
                    Keys(spec, "not"); BuildGuard(selector, spec.Get("not"), tokens, depth + 1); tokens.Add("not"); return;
                }
                if (!spec.Get("predicate").IsNil())
                {
                    if (++predicateCount > 32) throw new ScriptRuntimeException("Native guard predicate limit exceeded.");
                    var kind = String(spec.Get("predicate"));
                    var firstPredicateOperand = selector.Guards.Count;
                    switch (kind)
                    {
                        case "alive":
                            Keys(spec, "predicate", "target");
                            Add(Operand(spec.Get("target"), typeof(UnityEngine.GameObject)));
                            break;
                        case "withinDistance":
                            Keys(spec, "predicate", "target", "range");
                            Add(Operand(spec.Get("target"), typeof(UnityEngine.GameObject)));
                            Add(Operand(spec.Get("range"), typeof(float), true));
                            break;
                        case "visible":
                            Keys(spec, "predicate", "target", "range", "angle", "mask", "offset");
                            Add(Operand(spec.Get("target"), typeof(UnityEngine.GameObject)));
                            Add(Operand(spec.Get("range"), typeof(float), true));
                            Add(Operand(spec.Get("angle"), typeof(float), true));
                            Add(Operand(spec.Get("mask"), typeof(int)));
                            Add(Operand(spec.Get("offset"), typeof(UnityEngine.Vector3)));
                            break;
                        case "grounded":
                            Keys(spec, "predicate");
                            break;
                        default: throw new ScriptRuntimeException("Unknown pure guard predicate: " + kind);
                    }
                    tokens.Add("pred:" + kind + ":" + firstPredicateOperand.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    return;
                }
                Keys(spec, "variable", "operator", "value");
                var left = Variable(String(spec.Get("variable")));
                var op = String(spec.Get("operator"));
                if (op != "eq" && op != "ne" && op != "gt" && op != "ge" && op != "lt" && op != "le") throw new ScriptRuntimeException("Unknown guard comparison.");
                if (left.Type != typeof(bool) && left.Type != typeof(string) && left.Type != typeof(int) && left.Type != typeof(float)) throw new ScriptRuntimeException("Guard comparison requires a scalar.");
                if (op != "eq" && op != "ne" && left.Type != typeof(int) && left.Type != typeof(float)) throw new ScriptRuntimeException("Ordering requires a numeric guard.");
                var first = Add(left); var second = Add(Operand(spec.Get("value"), left.Type));
                tokens.Add("cmp:" + first.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + second.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + op);
                return;
            }
            tokens.Add(Add(Operand(value, typeof(bool))).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        private BlackboardVariable Variable(string name) => variables.TryGetValue(name, out var variable) ? variable : throw new ScriptRuntimeException("Unknown blackboard variable: " + name);

        private BlackboardVariable Operand(DynValue value, Type type, bool nonnegative = false)
        {
            BlackboardVariable result;
            if (value.Type == DataType.Table && !value.Table.Get("var").IsNil())
            {
                Keys(value.Table, "var");
                result = Variable(String(value.Table.Get("var")));
                if (result.Type != type) throw new ScriptRuntimeException("Blackboard operand type mismatch.");
            }
            else result = values.Variable(type, value);
            if (nonnegative && System.Convert.ToDouble(result.ObjectValue) < 0) throw new ScriptRuntimeException("Duration or frame count cannot be negative.");
            return result;
        }

        internal static void Keys(Table table, params string[] names)
        {
            if (table.MetaTable != null) throw new ScriptRuntimeException("Behavior definitions must be plain Lua tables.");
            foreach (var pair in table.Pairs)
                if (!pair.Value.IsNil() && (pair.Key.Type != DataType.String || !names.Contains(pair.Key.String, StringComparer.Ordinal)))
                    throw new ScriptRuntimeException("Unexpected behavior definition field.");
        }
    }
}
