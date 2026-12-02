using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Characters;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Networking.Characters;
using Horizen.Persistence;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Traits;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Horizen.Entities.LuaValues;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        private readonly Dictionary<ulong, RecipeSimulation> recipeSimulations = new Dictionary<ulong, RecipeSimulation>();
        private readonly HashSet<ResourceScope> recipePending = new HashSet<ResourceScope>();
        private readonly Dictionary<ulong, NetworkRecipeProxy> announcedRecipes = new Dictionary<ulong, NetworkRecipeProxy>();

        private void RegisterRecipes(Table network)
        {
            var module = new Table(script);
            network.Set("Recipes", DynValue.NewTable(module));
            Bind(module, "validate", 1, 1, a => { NetworkRecipeBlueprint.Parse(script, a[0]); return DynValue.True; });
            Bind(module, "spawn", 1, 2, a => SpawnRecipe(a[0], a.Count == 2 ? String(a[1]) : null));
            Bind(module, "getAll", 0, 0, a =>
            {
                Running(); RequireVariableSession(); return List(manager.SpawnManager.SpawnedObjects.Values.Where(value => value != null && value.IsSpawned && value.GetComponent<NetworkRecipeProxy>() != null).OrderBy(value => value.NetworkObjectId).Select(Wrap));
            });
            Bind(module, "getRecipe", 1, 1, a =>
            {
                var proxy = RequireRecipeProxy(a[0]);
                var bytes = proxy.ReadRecipe();
                return bytes == null ? DynValue.Nil : LuaDataCodec.Decode(script, bytes);
            });
            Bind(module, "getSnapshot", 1, 1, a => RecipeSnapshot(RequireRecipeProxy(a[0])));
            RegisterRecipeContent(module);
            Bind(module, "getPresentation", 1, 1, a => GetRecipePresentation(RequireRecipeProxy(a[0])));
            Bind(module, "getSimulation", 1, 1, a =>
            {
                var simulation = RequireSimulation(a[0]);
                return simulation.Record.Entity.Handle;
            });
            Bind(module, "capture", 1, 1, a => CaptureRecipe(RequireSimulation(a[0])));
            Bind(module, "captureWorld", 1, 1, a => CaptureRecipeWorld(a[0]));
            Bind(module, "restoreWorld", 1, 1, a => RestoreRecipeWorld(a[0]));
            Bind(module, "reserveIdentity", 3, 4, a => ReserveRecipeIdentity(RequireSimulation(a[0]), Identity(a[1]), ControlIntentPolicy.Parse(Table(a[2])), a.Count == 4 ? Gameplay.StageNineValues.Positive(a[3], 3600) : 300));
            Bind(module, "reclaim", 1, 1, a => ReclaimRecipe(ParseId(a[0])));
            Bind(module, "releaseIdentity", 1, 1, a => { Server(); return DynValue.NewBoolean(recipeReservations.Remove(Identity(a[0]))); });
            Bind(module, "despawn", 1, 1, a => { var simulation = RequireSimulation(a[0]); simulation.Scope.Dispose(); return DynValue.True; });
        }

        private NetworkRecipeProxy RequireRecipeProxy(DynValue handle)
        {
            Running(); RequireVariableSession();
            return Resolve(handle).GetComponent<NetworkRecipeProxy>() ?? throw new ArgumentException("Expected a recipe carrier.");
        }

        private RecipeSimulation RequireSimulation(DynValue handle)
        {
            Server();
            var proxy = RequireRecipeProxy(handle);
            if (!recipeSimulations.TryGetValue(proxy.NetworkObjectId, out var simulation) || simulation.Proxy != proxy || !simulation.Record.Alive)
                throw new InvalidOperationException("Recipe simulation is unavailable.");
            simulation.Permit.Require(simulation.Record);
            return simulation;
        }

        /// <summary>Constructs a local native character and loadout before publishing the network carrier.</summary>
        private DynValue SpawnRecipe(DynValue input, string map)
        {
            Server(); RequireVariableSession();
            if (sceneChange != null || sceneFault) throw new InvalidOperationException("Wait for synchronized scene completion.");
            if (recipeSimulations.Count + recipePending.Count >= 32) throw new InvalidOperationException("Recipe simulation capacity exceeded.");
            var blueprint = NetworkRecipeBlueprint.Parse(script, input);
            if (!prefabs.TryGetValue(blueprint.Carrier, out var prefab)) throw new ArgumentException("Register the authored recipe carrier before networking.");
            NetworkRecipeProxy.ValidatePrefab(prefab);
            if (map != null && (!networkScenes.Contains(map) || !loadedNetworkScenes.Contains(map) || !IsSceneLoaded(map))) throw new ArgumentException("Expected a loaded synchronized scene.");
            var session = wireScope;
            var lifetime = session.CreateChild("network-recipe");
            recipePending.Add(lifetime);
            var permit = new ServerRecipePermit(lifetime, () => !disposed && wireScope == session && !session.IsDisposed && ownsSession && manager != null && manager.IsServer && manager.IsListening && !manager.ShutdownInProgress && !sceneFault);
            var simulation = new RecipeSimulation(lifetime, permit, blueprint.Carrier) { ConstructionRecipe = blueprint.Character };
            LuaOperation creation = null, item = null;
            var index = 1;
            var modelApplied = false;
            var committed = false;
            var deadline = scheduler.RealTime + 60;
            try
            {
                lifetime.Track(new WireCleanup(() => ReleaseRecipe(simulation)));
                creation = characters.CreateRecipe(blueprint.Character, lifetime, permit);
                return scheduler.Token(scheduler.CreateOperation(lifetime, op =>
                {
                    permit.Require(lifetime);
                    if (sceneChange != null || scheduler.RealTime >= deadline) throw new InvalidOperationException("Recipe construction interrupted by scene transition or timeout.");
                    if (!RecipeReady(creation)) return;
                    simulation.Record ??= characters.Resolve(creation.Result);
                    permit.Require(simulation.Record);
                    if (!simulation.Record.Control.MutationReady) return;
                    if (!modelApplied)
                    {
                        if (blueprint.ModelIndex != 0) ApplyRecipeModel(simulation, blueprint.ModelIndex);
                        modelApplied = true;
                    }
                    if (blueprint.HasInventory)
                    {
                        var inventory = simulation.Record.Inventory;
                        if (!inventory.Available) return;
                        if (item != null)
                        {
                            if (!RecipeReady(item)) return;
                            item = null; index++;
                        }
                        if (index <= blueprint.Items.Length)
                        {
                            item = scheduler.Resolve(inventory.BuildNetworkItem(blueprint.Items.Get(index), permit));
                            return;
                        }
                        inventory.RestoreNetworkStacks(blueprint.Stacks, permit);
                    }
                    ApplyRecipeAttributes(simulation.Record.Locomotion, blueprint.Attributes);
                    simulation.Record.Control.PrepareRecipeMovement();
                    var actor = simulation.Record.Entity.Object;
                    if (map != null)
                    {
                        if (!loadedNetworkScenes.Contains(map) || !IsSceneLoaded(map)) throw new InvalidOperationException("Recipe scene was unloaded.");
                        SceneManager.MoveGameObjectToScene(actor, SceneManager.GetSceneByName(map));
                    }
                    var options = Row(("position", Vector(script, actor.transform.position)), ("rotation", Rotation(script, actor.transform.rotation)), ("scene", map == null ? DynValue.Nil : DynValue.NewString(map))).Table;
                    var handle = Spawn(blueprint.Carrier, options, recipeProxy: true);
                    simulation.Proxy = Resolve(handle).GetComponent<NetworkRecipeProxy>();
                    simulation.Id = simulation.Proxy.NetworkObjectId;
                    simulation.Proxy.Sample(simulation.Record.Locomotion, true);
                    op.RequireCommit();
                    simulation.Proxy.PublishRecipe(blueprint.PublicBytes);
                    SampleRecipePresentation(simulation, true);
                    recipeSimulations.Add(simulation.Id, simulation);
                    recipePending.Remove(lifetime);
                    entities.Events.EmitBatch(new[] {
                        ("global:character.created", simulation.Record.Entity.Handle),
                        ("global:network.recipeReady", Row(("id", Id(simulation.Id)), ("character", handle)))
                    });
                    simulation.Record.PendingRecipe = false;
                    simulation.Record.Entity.PendingPublication = false;
                    announcedRecipes[simulation.Id] = simulation.Proxy;
                    committed = true;
                    op.Complete(handle);
                }, () => { if (!committed) lifetime.Dispose(); }));
            }
            catch { lifetime.Dispose(); throw; }
        }

        private static bool RecipeReady(LuaOperation operation)
        {
            if (!operation.IsDone) return false;
            if (operation.Error != null) throw new InvalidOperationException(operation.Error);
            return true;
        }

        private DynValue RecipeSnapshot(NetworkRecipeProxy proxy)
        {
            var json = proxy.State;
            var result = Row(("id", Id(proxy.NetworkObjectId)), ("ready", DynValue.NewBoolean(proxy.ReadRecipe() != null)), ("digest", DynValue.NewString(proxy.Digest)), ("position", Vector(script, proxy.Position)), ("rotation", Rotation(script, proxy.Rotation))).Table;
            if (!string.IsNullOrEmpty(json))
            {
                var state = JsonUtility.FromJson<NetworkRecipeProxy.PublicState>(json);
                if (state == null || state.schema != 1) throw new InvalidOperationException("Unsupported recipe snapshot.");
                result.Set("alive", DynValue.NewBoolean(state.alive)); result.Set("active", DynValue.NewBoolean(state.active));
                result.Set("grounded", DynValue.NewBoolean(state.grounded)); result.Set("moving", DynValue.NewBoolean(state.moving));
                result.Set("hasHealth", DynValue.NewBoolean(state.hasHealth)); result.Set("health", DynValue.NewNumber(state.health)); result.Set("maximumHealth", DynValue.NewNumber(state.maximumHealth));
                result.Set("movement", DynValue.NewString(state.movement ?? "")); result.Set("overflow", DynValue.NewBoolean(state.overflow));
                result.Set("equipped", List((state.equipped ?? Array.Empty<NetworkRecipeProxy.Equipment>()).Select(value => Row(("slot", DynValue.NewNumber(value.slot)), ("id", DynValue.NewNumber(value.id)), ("animatorItemId", DynValue.NewNumber(value.animatorItemId))))));
            }
            return DynValue.NewTable(result);
        }

        /// <summary>Exports portable construction plus supported idle equipment and stack state. No transient NGO IDs.</summary>
        private DynValue CaptureRecipe(RecipeSimulation simulation)
        {
            if (simulation.ContentOperation != null && !simulation.ContentOperation.IsDone) throw new InvalidOperationException("Wait for pending recipe content construction.");
            var character = characters.ExportRecipe(simulation.Record, DynValue.Nil, simulation.Permit);
            var result = Row(("schema", DynValue.NewNumber(1)), ("carrier", DynValue.NewString(simulation.Carrier)), ("character", character)).Table;
            var model = simulation.Record.Entity.Object.GetComponent<ModelManager>()?.ActiveModel;
            var modelIndex = Array.IndexOf(simulation.Record.ConstructionModels, model);
            if (modelIndex >= 0) result.Set("modelIndex", DynValue.NewNumber(modelIndex + 1));
            if (controls.Values.Any(value => value.Object == simulation.Proxy.NetworkObject)) throw new InvalidOperationException("Revoke logical possession before capturing an idle checkpoint.");
            if (!simulation.Record.Locomotion.isActiveAndEnabled || !simulation.Record.Locomotion.Alive || simulation.Record.Control.Abilities().Any(value => value.IsActive) || simulation.Record.Control.Effects().Any(value => value.IsActive))
                throw new InvalidOperationException("Checkpoint requires a live character with no active abilities or effects.");
            if (simulation.Record.Inventory.Available) simulation.Record.Inventory.CaptureNetworkLoadout(result, simulation.Permit);
            result.Set("attributes", CaptureRecipeAttributes(simulation.Record.Locomotion));
            var copy = DynValue.NewTable(result);
            NetworkRecipeBlueprint.Parse(script, copy);
            return LuaDataCodec.Copy(script, copy);
        }

        private static void ApplyRecipeAttributes(UltimateCharacterLocomotion native, Table rows)
        {
            var manager = native.GetComponent<AttributeManager>();
            var health = native.GetComponent<Health>();
            var changes = new List<(Opsive.UltimateCharacterController.Traits.Attribute Attribute, float Value)>();
            for (var i = 1; i <= rows.Length; i++)
            {
                var row = Table(rows.Get(i));
                var attribute = manager?.GetAttribute(String(row.Get("name"))) ?? throw new InvalidOperationException("Checkpoint attribute is missing from the reconstructed character.");
                var next = Number(row.Get("value"));
                if (attribute.MinValue != Number(row.Get("min")) || attribute.MaxValue != Number(row.Get("max")) || next < attribute.MinValue || next > attribute.MaxValue || health != null && attribute == health.HealthAttribute && next <= attribute.MinValue)
                    throw new InvalidOperationException("Checkpoint attribute bounds or health mismatch.");
                changes.Add((attribute, next));
            }
            foreach (var change in changes) change.Attribute.Value = change.Value;
            if (health != null && !health.IsAlive()) throw new InvalidOperationException("Checkpoint cannot reconstruct a dead character.");
        }

        private DynValue CaptureRecipeAttributes(UltimateCharacterLocomotion native)
        {
            var health = native.GetComponent<Health>();
            if (health != null && !health.IsAlive()) throw new InvalidOperationException("Checkpoint cannot capture dead characters.");
            var rows = new Table(script); var index = 0;
            var attributes = native.GetComponent<AttributeManager>()?.Attributes ?? Array.Empty<Opsive.UltimateCharacterController.Traits.Attribute>();
            if (attributes.Length > 32 || attributes.Any(value => value == null)) throw new InvalidOperationException("Unsupported attribute roster.");
            foreach (var attribute in attributes.OrderBy(value => value.Name, StringComparer.Ordinal))
                rows.Set(++index, Row(("name", DynValue.NewString(attribute.Name)), ("min", DynValue.NewNumber(attribute.MinValue)), ("max", DynValue.NewNumber(attribute.MaxValue)), ("value", DynValue.NewNumber(attribute.Value))));
            return DynValue.NewTable(rows);
        }

        private readonly Dictionary<string, RecipeReservation> recipeReservations = new Dictionary<string, RecipeReservation>(StringComparer.Ordinal);

        private void PruneRecipeReservations()
        {
            foreach (var pair in recipeReservations.ToArray())
                if (scheduler.RealTime >= pair.Value.Expires || pair.Value.Simulation.Scope.IsDisposed || cloudGateEnabled && !CloudMember(pair.Key)) recipeReservations.Remove(pair.Key);
        }

        private DynValue ReserveRecipeIdentity(RecipeSimulation simulation, string subject, ControlIntentPolicy policy, float seconds)
        {
            if (!admissionEnabled && !cloudGateEnabled || cloudGateEnabled && !CloudMember(subject)) throw new InvalidOperationException("Configure named admission and choose an eligible subject.");
            PruneRecipeReservations();
            if (recipeReservations.TryGetValue(subject, out var current) && current.Simulation != simulation || recipeReservations.Any(pair => pair.Key != subject && pair.Value.Simulation == simulation))
                throw new InvalidOperationException("Identity or simulation already reserved.");
            if (controls.Values.Any(value => value.Object == simulation.Proxy.NetworkObject && (!identities.TryGetValue(value.Peer, out var identity) || identity != subject)))
                throw new InvalidOperationException("Revoke a different controller before reserving this avatar.");
            policy.RequireIdentity = true;
            recipeReservations[subject] = new RecipeReservation(simulation, policy, scheduler.RealTime + seconds);
            return DynValue.True;
        }

        private DynValue ReclaimRecipe(ulong peer)
        {
            Server(); RequireVariableSession(); PruneRecipeReservations();
            if (!PeerReady(peer) || !identities.TryGetValue(peer, out var subject) || !recipeReservations.TryGetValue(subject, out var reservation)) return DynValue.False;
            if (reservation.Simulation.Proxy == null || !reservation.Simulation.Proxy.IsSpawned) return DynValue.False;
            return AssignControl(peer, reservation.Simulation.Proxy.NetworkObject, reservation.Policy);
        }

        private void CheckRecipeReservation(ulong peer, NetworkObject obj)
        {
            PruneRecipeReservations();
            foreach (var pair in recipeReservations)
                if (pair.Value.Simulation.Proxy != null && pair.Value.Simulation.Proxy.NetworkObject == obj && (!identities.TryGetValue(peer, out var identity) || identity != pair.Key))
                    throw new InvalidOperationException("Avatar is reserved for another admitted identity.");
        }

        private sealed class RecipeReservation
        {
            internal readonly RecipeSimulation Simulation;
            internal readonly ControlIntentPolicy Policy;
            internal double Expires;
            internal bool Automatic;
            internal float Grace;
            internal RecipeReservation(RecipeSimulation simulation, ControlIntentPolicy policy, double expires) { Simulation = simulation; Policy = policy; Expires = expires; }
        }

        /// <summary>Resolves a carrier to its actual native server simulation; clients cannot use this path.</summary>
        private bool TryGetRecipeSimulation(NetworkObject obj, out RecipeSimulation simulation)
        {
            simulation = null;
            if (obj == null || manager == null || !manager.IsServer || !ownsSession || !manager.IsListening || manager.ShutdownInProgress || obj.OwnerClientId != NetworkManager.ServerClientId || !obj.IsOwner || !obj.IsSpawned || !TryFind(obj.NetworkObjectId, out var current) || current != obj) return false;
            if (!recipeSimulations.TryGetValue(obj.NetworkObjectId, out var found) || found.Proxy == null || found.Proxy.NetworkObject != obj || !found.Record.Alive || found.Record.PendingRecipe || found.Scope.IsDisposed || !NetworkAuthority.IsRecipeSimulation(found.Record.Entity.Object) || NetworkAuthority.IsNetworked(found.Record.Entity.Object) || found.Record.Entity.Object.GetComponentInChildren<NetworkObject>(true) != null || found.Record.Entity.Object.GetComponentInChildren<Opsive.Shared.Networking.INetworkInfo>(true) != null) return false;
            simulation = found;
            return true;
        }

        private bool CanWriteControlled(NetworkObject obj) => TryGetRecipeSimulation(obj, out _) || CharacterReplicationCommands.CanWrite(obj, manager);

        private UltimateCharacterLocomotion RequireControlledNative(NetworkObject obj, bool active = true)
        {
            if (!TryGetRecipeSimulation(obj, out var simulation)) return CharacterReplicationCommands.Require(obj, manager, active);
            var native = simulation.Record.Locomotion;
            if (active && (!native.isActiveAndEnabled || native.ActiveMovementType == null)) throw new InvalidOperationException("Recipe simulation is inactive.");
            return native;
        }

        private void PollRecipes()
        {
            PruneRecipeReservations();
            foreach (var pair in announcedRecipes.ToArray())
                if (!TryFind(pair.Key, out var obj) || pair.Value == null || pair.Value.NetworkObject != obj) announcedRecipes.Remove(pair.Key);
            // NGO initial state and deltas supply late joiners; presentation loads are local and independently scoped.
            if (manager != null && !manager.IsServer && wireReady)
                foreach (var obj in manager.SpawnManager.SpawnedObjects.Values.ToArray())
                {
                    if (obj == null || !obj.IsSpawned || announcedRecipes.ContainsKey(obj.NetworkObjectId)) continue;
                    var proxy = obj.GetComponent<NetworkRecipeProxy>();
                    if (proxy == null || proxy.ReadRecipe() == null) continue;
                    try
                    {
                        var handle = Wrap(obj);
                        Emit("network.recipeReady", Row(("id", Id(obj.NetworkObjectId)), ("character", handle)));
                        announcedRecipes[obj.NetworkObjectId] = proxy;
                    }
                    catch (Exception error) { log.Warning("Recipe observer registration: " + error.Message); }
                }
            PollRemoteVisuals();
            foreach (var simulation in recipeSimulations.Values.ToArray())
            {
                try
                {
                    if (!simulation.Record.Alive || simulation.Proxy == null || !simulation.Proxy.IsSpawned || simulation.Proxy.OwnerClientId != NetworkManager.ServerClientId || !TryFind(simulation.Id, out var current) || current != simulation.Proxy.NetworkObject)
                    {
                        simulation.Scope.Dispose(); continue;
                    }
                    simulation.Permit.Require(simulation.Record);
                    simulation.Proxy.Sample(simulation.Record.Locomotion);
                    SampleRecipePresentation(simulation);
                }
                catch (Exception error)
                {
                    log.Warning("Recipe simulation stopped: " + error.Message);
                    try { simulation.Scope.Dispose(); }
                    catch (Exception cleanup) { log.Warning("Recipe cleanup: " + cleanup.Message); }
                }
            }
        }

        private void ReleaseRecipe(RecipeSimulation simulation)
        {
            recipePending.Remove(simulation.Scope);
            foreach (var pair in recipeReservations.Where(value => value.Value.Simulation == simulation).ToArray()) recipeReservations.Remove(pair.Key);
            if (simulation.Proxy != null)
            {
                announcedRecipes.Remove(simulation.Id);
                foreach (var control in controls.Values.Where(value => value.Object == simulation.Proxy.NetworkObject).ToArray())
                    try { RevokeControl(control.Peer, true); } catch (Exception error) { log.Warning("Recipe control cleanup: " + error.Message); }
            }
            if (recipeSimulations.TryGetValue(simulation.Id, out var existing) && existing == simulation) recipeSimulations.Remove(simulation.Id);
            try
            {
                if (simulation.Record != null && simulation.Record.Entity.Object != null)
                {
                    simulation.Record.Entity.Object.SetActive(false);
                    entities.RequestDestroy(simulation.Record.Entity);
                }
            }
            finally
            {
                if (simulation.Proxy != null && simulation.Proxy.IsSpawned && manager != null && manager.IsServer && !manager.ShutdownInProgress)
                    simulation.Proxy.NetworkObject.Despawn(true);
            }
        }

        private void StopRecipes()
        {
            StopRemoteVisuals();
            var scopes = recipePending.Concat(recipeSimulations.Values.Select(value => value.Scope)).Distinct().ToArray();
            var failures = new List<Exception>();
            foreach (var scope in scopes) try { scope.Dispose(); } catch (Exception error) { failures.Add(error); }
            recipePending.Clear(); recipeSimulations.Clear(); announcedRecipes.Clear(); recipeReservations.Clear();
            if (failures.Count != 0) throw new AggregateException("Recipe simulation cleanup failed.", failures);
        }

        private sealed class RecipeSimulation
        {
            internal readonly ResourceScope Scope;
            internal readonly ServerRecipePermit Permit;
            internal readonly string Carrier;
            internal CharacterService.Record Record;
            internal NetworkRecipeProxy Proxy;
            internal ulong Id;
            internal DynValue ConstructionRecipe;
            internal LuaOperation ContentOperation;
            internal double NextVisualSample;
            internal string VisualKey, VisualDescription = "";
            internal bool VisualWarning;
            internal RecipeSimulation(ResourceScope scope, ServerRecipePermit permit, string carrier)
            {
                Scope = scope; Permit = permit; Carrier = carrier;
            }
        }
    }
}
