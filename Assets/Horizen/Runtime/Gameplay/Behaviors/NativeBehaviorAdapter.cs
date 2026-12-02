using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using Unity.Behavior;
using UnityEngine;

namespace Horizen.Gameplay.Behaviors
{
    /// <summary>Isolates the internal graph construction surface of Unity Behavior 1.0.17.</summary>
    internal sealed class NativeBehaviorAdapter
    {
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private readonly Assembly assembly = typeof(BehaviorGraph).Assembly;
        private readonly Dictionary<(Type, string), FieldInfo> fields = new Dictionary<(Type, string), FieldInfo>();
        private readonly Dictionary<string, Type> types = new Dictionary<string, Type>(StringComparer.Ordinal);

        internal object Create(string name)
        {
            if (!types.TryGetValue(name, out var type))
            {
                type = assembly.GetType(name, false) ?? throw new InvalidOperationException("Unity Behavior 1.0.17 type missing: " + name);
                types.Add(name, type);
            }
            return Activator.CreateInstance(type, true);
        }

        private FieldInfo Field(Type type, string name)
        {
            if (fields.TryGetValue((type, name), out var field)) return field;
            for (var current = type; current != null; current = current.BaseType)
            {
                field = current.GetField(name, Members | BindingFlags.DeclaredOnly);
                if (field == null) continue;
                fields.Add((type, name), field);
                return field;
            }
            throw new InvalidOperationException("Unsupported Unity Behavior runtime member: " + type.FullName + "." + name);
        }

        internal object Read(object target, string field) => Field(target.GetType(), field).GetValue(target);
        internal void Write(object target, string field, object value) => Field(target.GetType(), field).SetValue(target, value);

        /// <summary>Queries native blackboard metadata without exposing reflection to scripts.</summary>
        internal bool IsShared(BlackboardReference blackboard, BlackboardVariable variable)
        {
            var property = typeof(BlackboardReference).GetProperty("SourceBlackboardAsset", Members);
            if (property == null) throw new InvalidOperationException("Native source blackboard metadata is unavailable.");
            var asset = property.GetValue(blackboard);
            if (asset == null) return false;
            var method = asset.GetType().GetMethod("IsSharedVariable", Members);
            if (method == null) throw new InvalidOperationException("Native shared-variable metadata is unavailable.");
            return (bool)method.Invoke(asset, new[] { Read(variable, "GUID") });
        }

        internal IEnumerable<Node> Roots(BehaviorGraph graph)
        {
            foreach (var module in (IList)Read(graph, "Graphs"))
                if (Read(module, "Root") is Node root) yield return root;
        }

        internal void AssignId(object target, string name)
        {
            var field = Field(target.GetType(), name);
            var generator = field.FieldType.GetMethod("Generate", Members, null, Type.EmptyTypes, null);
            if (generator == null || !generator.IsStatic) throw new InvalidOperationException("Unity Behavior GUID generator missing.");
            field.SetValue(target, generator.Invoke(null, null));
        }

        internal BehaviorGraph CreateGraph(string name, out object module, out BlackboardReference blackboard)
        {
            var graph = ScriptableObject.CreateInstance<BehaviorGraph>();
            try
            {
                graph.name = name;
                graph.hideFlags = HideFlags.DontSave;
                module = Create("Unity.Behavior.BehaviorGraphModule");
                AssignId(module, "AuthoringAssetID");
                ((IList)Read(graph, "Graphs")).Add(module);
                blackboard = (BlackboardReference)Read(module, "BlackboardReference");
                var self = new BlackboardVariable<GameObject> { Name = "Self" };
                var selfId = Field(typeof(BehaviorGraph), "k_GraphSelfOwnerID").GetValue(null);
                Write(self, "GUID", selfId);
                blackboard.Blackboard.Variables.Add(self);
                // Graph initialization creates native blackboard metadata after cloning.
                return graph;
            }
            catch
            {
                Destroy(graph);
                throw;
            }
        }

        internal Node CreateNode(string name, object module)
        {
            var node = Create(name) as Node ?? throw new InvalidOperationException("Expected a native Unity Behavior node.");
            return InitializeNode(node, module);
        }

        internal Node InitializeNode(Node node, object module)
        {
            AssignId(node, "ID");
            Write(node, "Graph", module);
            return node;
        }

        internal void Connect(Node parent, Node child)
        {
            if (parent is Composite composite) composite.Add(child);
            else if (parent is Modifier modifier && modifier.Child == null) modifier.Add(child);
            else throw new InvalidOperationException("Invalid native node connection.");
        }

        internal Node Root(BehaviorGraph graph)
        {
            var modules = (IList)Read(graph, "Graphs");
            return modules.Count == 0 ? null : Read(modules[0], "Root") as Node;
        }

        internal static IEnumerable<Node> Children(Node node)
        {
            if (node is Composite composite)
            {
                foreach (var child in composite.Children) yield return child;
                if (node.GetType().FullName == "Unity.Behavior.BranchingConditionComposite")
                {
                    foreach (var name in new[] { "True", "False" })
                        if (node.GetType().GetField(name, Members)?.GetValue(node) is Node branch && !composite.Children.Contains(branch)) yield return branch;
                }
            }
            else if (node is Modifier modifier && modifier.Child != null) yield return modifier.Child;
            else if (node is Join join && join.Child != null) yield return join.Child;
        }

        internal static void Destroy(UnityEngine.Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(value);
            else UnityEngine.Object.DestroyImmediate(value);
        }
    }
}
