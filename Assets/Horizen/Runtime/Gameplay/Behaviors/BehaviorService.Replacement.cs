using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Horizen.Entities;
using Horizen.Gameplay.Behaviors.Tasks;
using Horizen.Lifetimes;
using Horizen.Networking;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Unity.Behavior;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay.Behaviors
{
    internal sealed partial class BehaviorService
    {
        private readonly Dictionary<long, LuaOperation> replacements = new Dictionary<long, LuaOperation>();

        /// <summary>Prevalidates a new topology, then replaces a managed native graph outside traversal.</summary>
        private DynValue ReplaceGraph(EntityRecord entity, Table definition, DynValue options)
        {
            ExecutionPolicy.RequireGlobalMutation("Behavior.replace");
            if (disposed || replacements.ContainsKey(entity.Id) || !instances.TryGetValue(entity.Id, out var original) || !original.Alive || original.Authored || original.RequiresOffline)
                throw new ScriptRuntimeException("Expected an available compiled behavior agent without dynamic native subgraphs.");
            original.RequireAuthority();
            ExecutionPolicy.RequireMutation(original.Signals.LuaScope);
            var owner = original.Owner;
            ExecutionPolicy.RequireAllocation(owner);
            var settings = options.IsNil() ? new Table(script) : Table(options);
            BehaviorCompiler.Keys(settings, "preserve", "start", "blackboard");
            var mode = settings.Get("preserve").IsNil() ? "matching" : String(settings.Get("preserve"));
            if (mode != "matching" && mode != "exact" && mode != "reset") throw new ScriptRuntimeException("Unknown replacement preservation policy.");
            bool? start = settings.Get("start").IsNil() ? (bool?)null : Boolean(settings.Get("start"));
            var temporary = owner.CreateChild("behavior-replacement");
            LuaOperation operation = null;
            ResourceScope.Registration entityLink = null, serverLink = null;
            try
            {
                var template = ResolveTemplate(Compile(definition, temporary));
                if (template.RequiresOffline) throw new ScriptRuntimeException("Replacement does not support dynamic native subgraphs.");
                var changes = new Dictionary<string, object>(StringComparer.Ordinal);
                if (!settings.Get("blackboard").IsNil())
                {
                    var overrides = Table(settings.Get("blackboard"));
                    if (overrides.MetaTable != null || overrides.Pairs.Count() > 128) throw new ScriptRuntimeException("Invalid replacement overrides.");
                    foreach (var pair in overrides.Pairs)
                    {
                        var name = String(pair.Key);
                        if (name == "Self" || !template.Graph.BlackboardReference.GetVariable(name, out BlackboardVariable variable)) throw new ScriptRuntimeException("Unknown or read-only replacement variable: " + name);
                        changes.Add(name, values.Convert(variable.Type, pair.Value));
                    }
                }
                // Reject incompatible schemas and unsupported data before ending the original graph.
                TransferVariables(original, template, mode, changes);
                Dictionary<string, object> snapshot = null;
                var stopped = false;
                var shouldStart = false;
                var frame = 0;
                var deadline = scheduler.RealTime + 5;
                operation = scheduler.CreateOperation(owner, pending =>
                {
                    pending.RequireCommit();
                    if (disposed || !entity.Alive || !entity.Object.activeInHierarchy || scheduler.RealTime >= deadline ||
                        (original.ServerScope != null ? network.BehaviorScope(entity.Object) != original.ServerScope : NetworkAuthority.SessionActive || NetworkAuthority.IsNetworked(entity.Object) || NetworkAuthority.IsRecipeSimulation(entity.Object)))
                        throw new InvalidOperationException("Behavior replacement lost authority or timed out.");
                    if (!stopped)
                    {
                        if (!original.Alive || !original.HasAuthority || !instances.TryGetValue(entity.Id, out var current) || current != original) throw new InvalidOperationException("Original behavior changed before replacement.");
                        snapshot = TransferVariables(original, template, mode, changes);
                        shouldStart = start ?? original.Runtime.IsRunning;
                        original.Stop();
                        original.Dispose();
                        stopped = true;
                        frame = Time.frameCount;
                        return;
                    }
                    // Destroy is deferred in Play Mode. Never overlap native relays or graph agents.
                    if (Time.frameCount == frame || entity.Object.GetComponent<BehaviorGraphAgent>() != null || entity.Object.GetComponent<BehaviorSignalRelay>() != null) return;
                    if (instances.ContainsKey(entity.Id)) throw new InvalidOperationException("Another behavior agent appeared during replacement.");
                    foreach (var pair in snapshot.ToArray()) snapshot[pair.Key] = CopyTransferValue(pair.Value);
                    var config = new Table(script);
                    config.Set("start", DynValue.NewBoolean(shouldStart));
                    pending.RequireCommit();
                    var handle = Attach(entity, template, DynValue.NewTable(config), owner, true, snapshot);
                    pending.Complete(handle);
                }, () =>
                {
                    replacements.Remove(entity.Id);
                    entityLink?.Dispose();
                    serverLink?.Dispose();
                    temporary.Dispose();
                });
                replacements.Add(entity.Id, operation);
                entityLink = entity.Scope.TrackDependency(operation);
                if (original.ServerScope != null) serverLink = original.ServerScope.TrackDependency(operation);
                return scheduler.Token(operation);
            }
            catch
            {
                operation?.Dispose();
                temporary.Dispose();
                throw;
            }
        }

        private Dictionary<string, object> TransferVariables(Instance original, Template replacement, string mode, Dictionary<string, object> overrides)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            var old = original.Agent.BlackboardReference.Blackboard.Variables.Where(variable => variable.Name != "Self").ToDictionary(variable => variable.Name, StringComparer.Ordinal);
            var next = replacement.Graph.BlackboardReference.Blackboard.Variables.Where(variable => variable.Name != "Self").ToDictionary(variable => variable.Name, StringComparer.Ordinal);
            if (mode == "exact" && (old.Count != next.Count || old.Any(pair => !next.TryGetValue(pair.Key, out var variable) || variable.Type != pair.Value.Type)))
                throw new ScriptRuntimeException("Exact graph replacement requires the same blackboard schema.");
            if (mode != "reset")
                foreach (var pair in old)
                    if (next.TryGetValue(pair.Key, out var variable) && variable.Type == pair.Value.Type)
                    {
                        if (BehaviorValues.Name(variable.Type) == null) throw new ScriptRuntimeException("Unsupported replacement variable: " + pair.Key);
                        result.Add(pair.Key, CopyTransferValue(pair.Value.ObjectValue));
                    }
            foreach (var pair in overrides) result[pair.Key] = CopyTransferValue(pair.Value);
            return result;
        }

        /// <summary>Retains only typed same-session references and copies list storage; no live node state is transferred.</summary>
        private static object CopyTransferValue(object value)
        {
            if (value == null) return null;
            if (value is UnityEngine.Object native)
            {
                if (native == null) throw new ScriptRuntimeException("Replacement blackboard contains an expired native reference.");
                return native;
            }
            if (value is IList list)
            {
                if (list.Count > 128 || BehaviorValues.Name(value.GetType()) == null) throw new ScriptRuntimeException("Unsupported replacement blackboard list.");
                var copy = (IList)Activator.CreateInstance(value.GetType());
                foreach (var item in list) copy.Add(CopyTransferValue(item));
                return copy;
            }
            if (!Portable(value.GetType())) throw new ScriptRuntimeException("Unsupported replacement blackboard data.");
            return value;
        }
    }
}
