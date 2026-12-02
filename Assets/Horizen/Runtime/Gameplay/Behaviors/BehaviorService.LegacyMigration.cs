using System;
using System.Linq;
using System.Collections.Generic;
using Horizen.Persistence;
using MoonSharp.Interpreter;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay.Behaviors
{
    internal sealed partial class BehaviorService
    {
        /// <summary>Converts a normalized, data-only legacy task export and validates it through the native compiler.</summary>
        private DynValue MigrateLegacy(DynValue input, DynValue aliases)
        {
            var source = Table(LuaDataCodec.Copy(script, input));
            BehaviorCompiler.Keys(source, "schema", "name", "blackboard", "root", "repeat");
            if (source.Get("schema").Type != DataType.Number || source.Get("schema").Number != 1)
                throw new ArgumentException("Unsupported normalized legacy behavior schema.");
            var mapping = aliases.IsNil() ? new Table(script) : Table(LuaDataCodec.Copy(script, aliases));
            if (mapping.Pairs.Count() > 512) throw new ArgumentException("Too many explicit legacy mappings.");
            var known = new HashSet<string>(BehaviorCompiler.AllTypes, StringComparer.Ordinal) { "subgraph" };
            foreach (var pair in mapping.Pairs)
            {
                String(pair.Key);
                if (!known.Contains(String(pair.Value))) throw new ArgumentException("Mapping target is not a registered native adapter: " + pair.Value);
            }
            var count = 0;
            var warnings = new Table(script);
            var used = new Table(script);
            var nodes = new Table(script);
            Table ConvertNode(Table node, string path, int depth)
            {
                if (++count > 256 || depth > 24) throw new ArgumentException("Legacy behavior exceeds native graph limits.");
                BehaviorCompiler.Keys(node, "task", "id", "fields", "children", "child", "root", "abort", "guards", "branchAborts");
                var task = String(node.Get("task"));
                var mapped = mapping.Get(task);
                var name = mapped.IsNil() ? task : String(mapped);
                if (!known.Contains(name)) throw new ArgumentException(path + ": unsupported legacy task " + task + "; supply an explicit reviewed mapping or implement a native adapter.");
                var descriptor = BehaviorCompiler.DescribeFlow(script, name);
                var flow = !descriptor.IsNil();
                var canonical = flow ? String(descriptor.Table.Get("canonical")) : name;
                var result = new Table(script);
                result.Set("type", DynValue.NewString(canonical));
                result.Set("id", node.Get("id").IsNil() ? DynValue.NewString(path) : node.Get("id"));
                var fields = node.Get("fields").IsNil() ? new Table(script) : Table(node.Get("fields"));
                foreach (var pair in fields.Pairs)
                {
                    var field = String(pair.Key);
                    if (field == "type" || field == "id" || field == "children" || field == "child" || field == "root" || field == "abort" || field == "guards" || field == "branchAborts")
                        throw new ArgumentException(path + ": structural fields must be exported separately.");
                    result.Set(field, pair.Value);
                }
                if (!node.Get("children").IsNil())
                {
                    var list = Table(node.Get("children"));
                    if (list.Length == 0 || list.Pairs.Count() != list.Length) throw new ArgumentException(path + ": invalid legacy children array.");
                    var children = new Table(script);
                    for (var i = 1; i <= list.Length; i++) children.Set(i, DynValue.NewTable(ConvertNode(Table(list.Get(i)), path + "." + i, depth + 1)));
                    result.Set("children", DynValue.NewTable(children));
                }
                foreach (var field in new[] { "child", "root" })
                    if (!node.Get(field).IsNil()) result.Set(field, DynValue.NewTable(ConvertNode(Table(node.Get(field)), path + "." + field, depth + 1)));
                if (!node.Get("abort").IsNil() || !node.Get("guards").IsNil() || !node.Get("branchAborts").IsNil())
                {
                    var abort = node.Get("abort").IsNil() ? "none" : String(node.Get("abort"));
                    if (abort != "none" || !node.Get("guards").IsNil() || !node.Get("branchAborts").IsNil())
                    {
                        if (canonical != "selector" && canonical != "reactiveSelector" && canonical != "sequence" && canonical != "reactiveSequence" || node.Get("guards").IsNil())
                            throw new ArgumentException(path + ": conditional abort requires an explicit per-child guard export on a selector or sequence.");
                        result.Set("type", DynValue.NewString(canonical == "sequence" || canonical == "reactiveSequence" ? "reactiveSequence" : "reactiveSelector"));
                        result.Set("abort", DynValue.NewString(abort));
                        result.Set("guards", node.Get("guards"));
                        if (!node.Get("branchAborts").IsNil()) result.Set("branchAborts", node.Get("branchAborts"));
                        warnings.Set(warnings.Length + 1, DynValue.NewString(path + ": review native conditional-abort scheduling against the original tree."));
                    }
                }
                used.Set(task, result.Get("type"));
                var trace = new Table(script);
                trace.Set("source", DynValue.NewString(task));
                trace.Set("target", result.Get("type"));
                trace.Set("id", result.Get("id"));
                nodes.Set(path, DynValue.NewTable(trace));
                return result;
            }
            var definition = new Table(script);
            foreach (var field in new[] { "name", "blackboard", "repeat" }) definition.Set(field, source.Get(field));
            definition.Set("root", DynValue.NewTable(ConvertNode(Table(source.Get("root")), "1", 1)));
            // Existing native compiler is the final authority on field, operand, graph and blackboard types.
            var graph = new BehaviorCompiler(adapter, values, lua, ResolveSubgraph).Compile(definition, out _);
            NativeBehaviorAdapter.Destroy(graph);
            var report = new Table(script);
            report.Set("definition", DynValue.NewTable(definition));
            report.Set("mappedTasks", DynValue.NewTable(used));
            report.Set("mappedNodes", DynValue.NewTable(nodes));
            report.Set("nodeCount", DynValue.NewNumber(count));
            report.Set("warnings", DynValue.NewTable(warnings));
            report.Set("requiresRuntimeQualification", DynValue.True);
            return LuaDataCodec.Copy(script, DynValue.NewTable(report));
        }
    }
}
