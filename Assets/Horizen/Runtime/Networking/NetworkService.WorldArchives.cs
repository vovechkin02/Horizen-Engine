using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Gameplay.Behaviors;
using Horizen.Lifetimes;
using Horizen.Networking.Characters;
using Horizen.Networking.Scripting;
using Unity.Netcode;
using Horizen.Persistence;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        private BehaviorService worldArchiveBehaviors;
        private bool restoringRecipeWorld;

        internal void ConfigureWorldArchives(BehaviorService behaviors) => worldArchiveBehaviors = behaviors;

        /// <summary>Captures a bounded server-private roster; never persists peers, tokens or transient network IDs.</summary>
        private DynValue CaptureRecipeWorld(DynValue input)
        {
            Server(); RequireVariableSession();
            if (worldArchiveBehaviors == null) throw new InvalidOperationException("Recipe world archives are unavailable.");
            if (restoringRecipeWorld || sceneChange != null || sceneFault || recipePending.Count != 0) throw new InvalidOperationException("Wait for network construction and scene synchronization.");
            var options = Table(input); Keys(options, "characters", "data", "variables");
            var rows = Table(options.Get("characters"));
            if (rows.MetaTable != null || rows.Pairs.Count() > 16) throw new ArgumentException("Archive supports at most sixteen recipe simulations.");
            var refs = new Table(script); var simulations = new SortedDictionary<string, RecipeSimulation>(StringComparer.Ordinal); var seen = new HashSet<RecipeSimulation>();
            foreach (var pair in rows.Pairs)
            {
                var key = PersistenceService.RecordName(pair.Key); var simulation = RequireSimulation(pair.Value);
                if (!seen.Add(simulation)) throw new ArgumentException("Duplicate simulation in archive.");
                simulations.Add(key, simulation); refs.Set(key, simulation.Record.Entity.Handle);
            }
            var saved = new Table(script);
            foreach (var pair in simulations)
            {
                var simulation = pair.Value; var row = new Table(script);
                if (simulation.Record.Entity.Scripts.Any(component => !component.Removed)) throw new InvalidOperationException("Server recipe Lua components require game-defined restoration.");
                row.Set("blueprint", CaptureRecipe(simulation));
                var map = simulation.Record.Entity.Object.scene.name;
                if (loadedNetworkScenes.Contains(map) && IsSceneLoaded(map)) row.Set("map", DynValue.NewString(map));
                row.Set("behavior", worldArchiveBehaviors.CaptureWorldGraph(simulation.Record.Entity, DynValue.NewTable(refs)));
                saved.Set(pair.Key, DynValue.NewTable(row));
            }
            var result = Row(("schema", DynValue.NewNumber(1)), ("characters", DynValue.NewTable(saved)), ("data", LuaDataCodec.Copy(script, options.Get("data")))).Table;
            if (!options.Get("variables").IsNil())
            {
                result.Set("schema", DynValue.NewNumber(2));
                var selection = Table(options.Get("variables")); WorldArchiveService.Dense(selection, 32);
                var values = new Table(script);
                var stable = simulations.ToDictionary(pair => pair.Value.Id, pair => pair.Key);
                foreach (var entry in selection.Pairs)
                {
                    var name = Name(entry.Value);
                    if (!values.Get(name).IsNil() || !variables.TryGetValue(name, out var variable) || variable.Read == "owner") throw new ArgumentException("Unknown, duplicate or peer-owned archive variable.");
                    var value = variable.Value;
                    if (variable.Type == "networkObject")
                    {
                        if (!stable.TryGetValue(ParseId(value), out var key)) throw new ArgumentException("Network variable references a carrier outside the saved roster.");
                        value = DynValue.NewString(key);
                    }
                    values.Set(name, Row(("type", DynValue.NewString(variable.Type)), ("readPermission", DynValue.NewString(variable.Read)), ("value", value)));
                }
                result.Set("variables", DynValue.NewTable(values));
            }
            return LuaDataCodec.Copy(script, DynValue.NewTable(result));
        }

        /// <summary>Reconstructs a server roster under fresh carrier identities, rolling back all candidates on failure.</summary>
        private DynValue RestoreRecipeWorld(DynValue input)
        {
            Server(); RequireVariableSession();
            if (worldArchiveBehaviors == null) throw new InvalidOperationException("Recipe world archives are unavailable.");
            if (restoringRecipeWorld || sceneChange != null || sceneFault || recipePending.Count != 0) throw new InvalidOperationException("Wait for network construction and scene synchronization.");
            var archive = Table(LuaDataCodec.Copy(script, input)); Keys(archive, "schema", "characters", "data", "variables"); var schema = Int(archive.Get("schema"), 1, 2);
            var rows = Table(archive.Get("characters"));
            if (rows.Pairs.Count() > 16 || rows.Pairs.Count() + recipeSimulations.Count > 32) throw new ArgumentException("Recipe archive exceeds simulation capacity.");
            var plans = new SortedDictionary<string, Table>(StringComparer.Ordinal);
            foreach (var pair in rows.Pairs)
            {
                var key = PersistenceService.RecordName(pair.Key); var row = Table(pair.Value); Keys(row, "blueprint", "map", "behavior");
                var blueprint = NetworkRecipeBlueprint.Parse(script, row.Get("blueprint"));
                if (!prefabs.TryGetValue(blueprint.Carrier, out var prefab)) throw new ArgumentException("Register archived carrier before restoration.");
                NetworkRecipeProxy.ValidatePrefab(prefab);
                if (!row.Get("map").IsNil())
                {
                    var map = String(row.Get("map"));
                    if (!networkScenes.Contains(map) || !loadedNetworkScenes.Contains(map) || !IsSceneLoaded(map)) throw new ArgumentException("Load the archived synchronized map first.");
                }
                if (!row.Get("behavior").IsNil())
                {
                    var graph = Table(row.Get("behavior")); Keys(graph, "definition", "checkpoint", "running"); Table(graph.Get("definition")); Table(graph.Get("checkpoint")); Boolean(graph.Get("running"));
                }
                plans.Add(key, row);
            }
            if (schema == 1 && !archive.Get("variables").IsNil()) throw new ArgumentException("Unexpected variables in schema 1 archive.");
            var variablePlans = schema == 2 ? ValidateArchiveVariables(Table(archive.Get("variables")), plans) : new SortedDictionary<string, Table>(StringComparer.Ordinal);
            var ordered = plans.ToArray(); var created = new List<RecipeSimulation>(); var carriers = new Table(script); var refs = new Table(script);
            var insertedVariables = new List<string>();
            var session = wireScope; var deadline = scheduler.RealTime + 120; var index = 0; LuaOperation pendingRecipe = null; LuaOperation batch = null; var committed = false;
            restoringRecipeWorld = true;
            try
            {
                batch = scheduler.CreateOperation(session, operation =>
                {
                    Server(); RequireVariableSession();
                    if (wireScope != session || sceneChange != null || sceneFault || scheduler.RealTime >= deadline) throw new InvalidOperationException("Recipe archive restoration interrupted.");
                    if (index < ordered.Length)
                    {
                        var pair = ordered[index];
                        if (pendingRecipe == null)
                        {
                            pendingRecipe = scheduler.Resolve(SpawnRecipe(pair.Value.Get("blueprint"), pair.Value.Get("map").IsNil() ? null : String(pair.Value.Get("map"))));
                            return;
                        }
                        if (!RecipeReady(pendingRecipe)) return;
                        var simulation = RequireSimulation(pendingRecipe.Result); created.Add(simulation);
                        carriers.Set(pair.Key, pendingRecipe.Result); refs.Set(pair.Key, simulation.Record.Entity.Handle);
                        pendingRecipe = null; index++; return;
                    }
                    for (var i = 0; i < ordered.Length; i++)
                        if (!ordered[i].Value.Get("behavior").IsNil()) worldArchiveBehaviors.RestoreWorldGraph(created[i].Record.Entity, Table(ordered[i].Value.Get("behavior")), DynValue.NewTable(refs), created[i].Scope);
                    for (var i = 0; i < ordered.Length; i++)
                        if (!ordered[i].Value.Get("behavior").IsNil() && Boolean(ordered[i].Value.Get("behavior").Table.Get("running"))) worldArchiveBehaviors.StartWorldGraph(created[i].Record.Entity);
                    // All wire values and variable names are validated again before any insertion.
                    var restoredVariables = PrepareArchiveVariables(variablePlans, carriers);
                    operation.RequireCommit();
                    foreach (var entry in restoredVariables) { variables.Add(entry.Name, entry.Variable); insertedVariables.Add(entry.Name); }
                    foreach (var entry in restoredVariables) PublishVariable(entry.Name, entry.Variable, entry.Bytes, false);
                    committed = true;
                    operation.Complete(Row(("characters", DynValue.NewTable(carriers)), ("simulations", DynValue.NewTable(refs)), ("data", archive.Get("data"))));
                }, () =>
                {
                    restoringRecipeWorld = false;
                    if (committed && batch?.Error == null) return;
                    var failures = new List<Exception>();
                    if (wireScope == session)
                        foreach (var name in insertedVariables)
                            try { RemoveVariable(name); } catch (Exception error) { failures.Add(error); }
                    if (pendingRecipe != null)
                    {
                        try
                        {
                            if (!pendingRecipe.IsDone) pendingRecipe.Dispose();
                            else if (pendingRecipe.Error == null && wireScope == session)
                            {
                                var candidate = RequireSimulation(pendingRecipe.Result);
                                if (!created.Contains(candidate)) created.Add(candidate);
                            }
                        }
                        catch (Exception error) { failures.Add(error); }
                    }
                    for (var i = created.Count - 1; i >= 0; i--)
                        try { created[i].Scope.Dispose(); } catch (Exception error) { failures.Add(error); }
                    if (failures.Count != 0) throw new AggregateException("Recipe world rollback incomplete.", failures);
                });
                return scheduler.Token(batch);
            }
            catch { restoringRecipeWorld = false; batch?.Dispose(); throw; }
        }
        /// <summary>Only explicitly selected server/public values may cross session boundaries; peer-owned values are never persisted.</summary>
        private SortedDictionary<string, Table> ValidateArchiveVariables(Table input, SortedDictionary<string, Table> roster)
        {
            if (input.Pairs.Count() > 32 || input.Pairs.Count() + variables.Count > 64) throw new ArgumentException("Archive variable capacity exceeded.");
            var result = new SortedDictionary<string, Table>(StringComparer.Ordinal);
            foreach (var pair in input.Pairs)
            {
                var name = Name(pair.Key); var row = Table(pair.Value); Keys(row, "type", "readPermission", "value");
                if (variables.ContainsKey(name)) throw new ArgumentException("Archive would overwrite an existing variable: " + name);
                var type = TypeName(row.Get("type")); var read = String(row.Get("readPermission"));
                if (type == "any" || type == "nil" || read != "everyone" && read != "server") throw new ArgumentException("Unsupported archive variable declaration.");
                var value = row.Get("value");
                if (type == "networkObject")
                {
                    if (!roster.ContainsKey(String(value))) throw new ArgumentException("Unresolved archived carrier reference.");
                    value = Id(0); // Validate packet size without retaining an old native object ID.
                }
                else value = ConvertWire(type, value, true);
                VariableBytes(name, new Variable(type, read, NetworkManager.ServerClientId, value));
                result.Add(name, row);
            }
            return result;
        }

        private List<(string Name, Variable Variable, byte[] Bytes)> PrepareArchiveVariables(SortedDictionary<string, Table> plans, Table carriers)
        {
            if (plans.Count + variables.Count > 64) throw new InvalidOperationException("Variable capacity changed during restoration.");
            var result = new List<(string Name, Variable Variable, byte[] Bytes)>();
            foreach (var pair in plans)
            {
                if (variables.ContainsKey(pair.Key)) throw new InvalidOperationException("Archive variable name was claimed during reconstruction.");
                var type = pair.Value.Get("type").String; var value = pair.Value.Get("value");
                if (type == "networkObject") value = carriers.Get(value.String);
                var variable = new Variable(type, pair.Value.Get("readPermission").String, NetworkManager.ServerClientId, NetworkWireCodec.Copy(script, ConvertWire(type, value, true)));
                result.Add((pair.Key, variable, VariableBytes(pair.Key, variable)));
            }
            return result;
        }
    }
}
