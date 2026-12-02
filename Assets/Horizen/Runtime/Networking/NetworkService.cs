using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Horizen.Assets;
using Horizen.Characters;
using Horizen.Core;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using Object = UnityEngine.Object;

namespace Horizen.Networking
{
    /// <summary>Owns one explicit NGO session, its prefab leases and native identity registry.</summary>
    internal sealed partial class NetworkService : IDisposable
    {
        private readonly Script script;
        private readonly EntityService entities;
        private readonly CharacterService characters;
        private readonly AssetService assets;
        private readonly LuaScheduler scheduler;
        private readonly ResourceScope root;
        private readonly IGameLog log;
        private readonly Func<bool> sceneBusy;
        private readonly Dictionary<string, GameObject> prefabs = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly HashSet<GameObject> registered = new HashSet<GameObject>();
        private readonly ResourceScope prefabScope = new ResourceScope("network-prefabs");
        private readonly Dictionary<ulong, Entry> observed = new Dictionary<ulong, Entry>();
        private NetworkManager manager;
        private readonly object nativeReservation = new object();
        private bool ownedManager, ownsSession, pending, disposed;
        private bool recycleConfigured, previousRecycleNetworkIds;
        private ushort previousProtocolVersion;
        private const ushort RecipePresentationProtocolVersion = Horizen.Configuration.GameManifest.NetworkProtocolVersion;
        private string role = "offline";
        private bool overflow;

        internal NetworkService(Script script, EntityService entities, CharacterService characters, AssetService assets, LuaScheduler scheduler, ResourceScope root, IGameLog log, Func<bool> sceneBusy)
        {
            this.script = script; this.entities = entities; this.characters = characters; this.assets = assets;
            this.scheduler = scheduler; this.root = root; this.log = log; this.sceneBusy = sceneBusy;
        }

        internal void Register()
        {
            var table = new Table(script); script.Globals.Set("Network", DynValue.NewTable(table));
            RegisterServices(table);
            RegisterDeployment(table);
            RegisterCharacters(table);
            RegisterWire(table);
            RegisterNetworkScenes(table);
            RegisterAdmission(table);
            RegisterControl(table);
            RegisterLoot(table);
            RegisterRecipes(table);
            Bind(table, "getBackend", 0, 0, a => DynValue.NewString("ngo"));
            Bind(table, "getStatus", 0, 0, a => Status());
            Bind(table, "configure", 0, 0, a => { Configure(); return DynValue.True; });
            Bind(table, "registerPrefab", 2, 2, a => RegisterPrefab(String(a[0]), String(a[1])));
            Bind(table, "getPrefabs", 0, 0, a => List(prefabs.Keys.OrderBy(x => x, StringComparer.Ordinal).Select(DynValue.NewString)));
            Bind(table, "startHost", 0, 1, a => Start("host", Options(a)));
            Bind(table, "startServer", 0, 1, a => Start("server", Options(a)));
            Bind(table, "startClient", 0, 1, a => Start("client", Options(a)));
            Bind(table, "stop", 0, 0, a => Stop());
            Bind(table, "getClients", 0, 0, a => { Server(); return List(manager.ConnectedClientsIds.Where(AdmissionVisiblePeer).Select(Id)); });
            Bind(table, "getLocalClientId", 0, 0, a => manager != null && ownsSession && manager.IsListening ? Id(manager.LocalClientId) : DynValue.Nil);
            Bind(table, "getPlayer", 1, 1, a =>
            {
                Server(); var id = ParseId(a[0]);
                return manager.ConnectedClients.TryGetValue(id, out var client) && client.PlayerObject != null && client.PlayerObject.IsSpawned ? Wrap(client.PlayerObject) : DynValue.Nil;
            });
            Bind(table, "getLocalPlayer", 0, 0, a =>
            {
                Running(); var player = manager.IsClient ? manager.LocalClient?.PlayerObject : null;
                return player != null && player.IsSpawned ? Wrap(player) : DynValue.Nil;
            });
            Bind(table, "spawn", 1, 2, a => Spawn(String(a[0]), a.Count == 2 ? Table(a[1]) : new Table(script)));
            Bind(table, "find", 1, 1, a => TryFind(ParseId(a[0]), out var value) ? Wrap(value) : DynValue.Nil);
            Bind(table, "getObjects", 0, 0, a => { Running(); return List(manager.SpawnManager.SpawnedObjects.Values.Where(x => x != null && x.IsSpawned).OrderBy(x => x.NetworkObjectId).Select(Wrap)); });
            Bind(table, "getInfo", 1, 1, a => Info(NetworkAuthority.Find(entities.Resolve(a[0]).Object)));
            Bind(table, "despawn", 1, 1, a => { Server(); var obj = Resolve(a[0]); if (obj.GetComponent<Characters.NetworkRecipeProxy>() != null) { ExecutionPolicy.RequireGlobalMutation("Network.Recipes.despawn"); RequireSimulation(a[0]).Scope.Dispose(); } else obj.Despawn(true); return DynValue.True; });
            Bind(table, "changeOwnership", 2, 2, a => { Server(); var obj = Resolve(a[0]); var owner = ParseId(a[1]); RequireClient(owner); CheckOwnershipChange(obj); obj.ChangeOwnership(owner); return DynValue.True; });
            Bind(table, "removeOwnership", 1, 1, a => { Server(); var obj = Resolve(a[0]); CheckOwnershipChange(obj); obj.RemoveOwnership(); return DynValue.True; });
            Bind(table, "disconnectClient", 1, 1, a => { Server(); var id = ParseId(a[0]); if (id == NetworkManager.ServerClientId) throw new ArgumentException("Use Network.stop for the server."); RequireClient(id); manager.DisconnectClient(id); return DynValue.True; });
        }

        private static Table Options(CallbackArguments a) => a.Count == 0 || a[0].IsNil() ? null : Table(a[0]);
        private static DynValue Id(ulong value) => DynValue.NewString(value.ToString(CultureInfo.InvariantCulture));
        internal static ulong ParseId(DynValue value)
        {
            if (value.Type != DataType.String || !ulong.TryParse(value.String, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || value.String != id.ToString(CultureInfo.InvariantCulture))
                throw new ScriptRuntimeException("Expected a canonical unsigned 64-bit ID string.");
            return id;
        }

        private void Configure()
        {
            if (disposed || !Application.isPlaying) throw new InvalidOperationException("NGO requires Play Mode.");
            if (CloudReserved && !CloudOwnsNetwork) throw new InvalidOperationException("Another VM owns a cloud network session.");
            if (manager != null) return;
            NativeNetworkReservation.Acquire(nativeReservation);
            try { ConfigureNative(); }
            catch
            {
                if (ownedManager && manager != null)
                {
                    Object.Destroy(manager.gameObject);
                    NativeNetworkReservation.Release(nativeReservation, manager);
                }
                else NativeNetworkReservation.Release(nativeReservation);
                manager = null;
                ownedManager = false;
                throw;
            }
        }

        private void ConfigureNative()
        {
            if (prefabs.Count != 0) throw new InvalidOperationException("Configured manager was destroyed; restart the game VM.");
            ownedManager = false;
            manager = NetworkManager.Singleton;
            if (recipeDirect && manager != null) { manager = null; throw new InvalidOperationException("Recipe-direct deployment does not adopt external NetworkManagers."); }
            if (manager != null && (manager.IsListening || manager.ShutdownInProgress)) { manager = null; throw new InvalidOperationException("Cannot take ownership of an existing running session."); }
            if (manager == null)
            {
                var host = new GameObject("Horizen Network Manager");
                host.SetActive(false);
                try
                {
                    var transport = host.AddComponent<UnityTransport>();
                    manager = host.AddComponent<NetworkManager>();
                    manager.NetworkConfig = new NetworkConfig { NetworkTransport = transport, EnableSceneManagement = false, ForceSamePrefabs = true };
                    Object.DontDestroyOnLoad(host);
                    host.SetActive(true);
                    ownedManager = true;
                }
                catch { Object.Destroy(host); manager = null; throw; }
            }
            if (manager.NetworkConfig == null || manager.NetworkConfig.NetworkTransport == null) throw new InvalidOperationException("Configure the native NetworkManager transport first.");
            // Prevent pooled object identity reuse within this session.
            previousRecycleNetworkIds = manager.NetworkConfig.RecycleNetworkIds;
            previousProtocolVersion = manager.NetworkConfig.ProtocolVersion;
            manager.NetworkConfig.ProtocolVersion = RecipePresentationProtocolVersion;
            recycleConfigured = true;
            manager.NetworkConfig.RecycleNetworkIds = false;
            manager.OnClientConnectedCallback += Connected;
            manager.OnClientDisconnectCallback += Disconnected;
        }

        private void Idle()
        {
            Configure();
            RequireIdleNetwork();
        }

        private void RequireIdleNetwork()
        {
            if (disposed || pending || CloudBusy || CloudReserved || manager != null && (manager.IsListening || manager.ShutdownInProgress))
                throw new InvalidOperationException("Another network operation or session is active.");
        }
        private void Running()
        {
            if (disposed || cloudConnecting || (CloudOwnsNetwork && CloudBusy) || manager == null || !ownsSession || !manager.IsListening || manager.ShutdownInProgress) throw new InvalidOperationException("No active Horizen NGO session.");
        }
        private void Server() { Running(); if (!manager.IsServer) throw new InvalidOperationException("Server authority is required."); }
        private static void CheckOwnershipChange(NetworkObject obj)
        {
            if (obj.IsPlayerObject || obj.GetComponent<UltimateCharacterLocomotion>() != null || obj.GetComponent<Inventory.NetworkLoot>() != null || obj.GetComponent<Characters.NetworkRecipeProxy>() != null)
                throw new InvalidOperationException("Player and UCC ownership changes require a character replication lifecycle adapter.");
        }
        private void RequireClient(ulong id)
        {
            if (id != NetworkManager.ServerClientId && (!manager.ConnectedClientsIds.Contains(id) || !AdmissionVisiblePeer(id))) throw new ArgumentException("Client is not connected.");
        }

        private static void ValidatePrefab(GameObject prefab)
        {
            NetworkPrefabValidation.Validate(prefab);
            if (prefab.GetComponent<UltimateCharacterLocomotion>() == null) return;
            var integration = Object.FindAnyObjectByType<GreedyVox.NetCode.NetCodeManager>();
            if (integration == null || integration.NetworkSettings == null)
                throw new InvalidOperationException("UCC networking requires an authored GreedyVox NetCodeManager with network settings.");
        }

        private DynValue RegisterPrefab(string key, string address)
        {
            Idle();
            if (prefabs.ContainsKey(key) || prefabs.Count >= 256) throw new ArgumentException("Duplicate prefab key or capacity exceeded.");
            pending = true;
            var stage = root.CreateChild("network-prefab");
            try
            {
                var load = assets.Load(address, "prefab", stage);
                return scheduler.Token(scheduler.CreateOperation(stage, op =>
                {
                    if (!load.IsDone) return;
                    if (load.Error != null) throw new InvalidOperationException(load.Error);
                    if (manager == null || manager.IsListening || manager.ShutdownInProgress) throw new InvalidOperationException("Manager changed during prefab loading.");
                    var lease = assets.Resolve(load.Result);
                    var prefab = lease.Value as GameObject;
                    ValidatePrefab(prefab);
                    CheckDeploymentPrefab(prefab);
                    if (prefabs.Values.Contains(prefab)) throw new ArgumentException("Prefab already registered under another key.");
                    if (!manager.NetworkConfig.Prefabs.Contains(prefab))
                    {
                        manager.AddNetworkPrefab(prefab);
                        if (!manager.NetworkConfig.Prefabs.Contains(prefab)) throw new InvalidOperationException("NGO rejected the prefab registration.");
                        registered.Add(prefab);
                    }
                    lease.TransferTo(prefabScope);
                    prefabs.Add(key, prefab);
                    op.Complete(DynValue.NewString(key));
                }, () => { pending = false; stage.Dispose(); }));
            }
            catch { pending = false; stage.Dispose(); throw; }
        }

        private DynValue Start(string mode, Table options)
        {
            Idle();
            CheckDirectDeployment(mode, options);
            if (cloudGateEnabled || cloudTicket != null) throw new InvalidOperationException("Disable cloud admission before direct networking.");
            if (sceneBusy()) throw new InvalidOperationException("Finish local scene operations before starting networking.");
            CheckNetworkSceneStartup();
            if (manager.NetworkConfig.PlayerPrefab != null)
            {
                if (manager.NetworkConfig.PlayerPrefab.GetComponent<Horizen.Networking.Characters.NetworkRecipeProxy>() != null) throw new InvalidOperationException("A recipe carrier cannot be an automatic player prefab.");
                ValidatePrefab(manager.NetworkConfig.PlayerPrefab);
            }
            var address = options == null || options.Get("address").IsNil() ? "127.0.0.1" : String(options.Get("address"));
            var listen = options == null || options.Get("listenAddress").IsNil() ? "127.0.0.1" : String(options.Get("listenAddress"));
            var port = options == null || options.Get("port").IsNil() ? 7777 : Gameplay.StageNineValues.Integer(options.Get("port"), 1, 65535);
            var timeout = options == null || options.Get("timeout").IsNil() ? 15 : Gameplay.StageNineValues.Positive(options.Get("timeout"), 120);
            if (!(manager.NetworkConfig.NetworkTransport is UnityTransport transport)) throw new InvalidOperationException("Direct connection requires UnityTransport.");
            pending = true;
            var started = false; var success = false; var deadline = scheduler.RealTime + timeout;
            try
            {
                return scheduler.Token(scheduler.CreateOperation(root, op =>
                {
                    if (!started)
                    {
                        if (sceneBusy()) throw new InvalidOperationException("Finish local scene operations before starting networking.");
                        CheckNetworkSceneStartup();
                        CheckDirectDeployment(mode, options);
                        PrepareAdmission(mode, options);
                        transport.SetConnectionData(address, (ushort)port, listen);
                        if (transport.Protocol != UnityTransport.ProtocolType.UnityTransport) throw new InvalidOperationException("Transport is still configured for Relay; restart with a direct UnityTransport configuration.");
                        // Do not let an Addressables scene load race with NGO scene synchronization.
                        ownsSession = true; role = mode;
                        started = mode == "host" ? manager.StartHost() : mode == "server" ? manager.StartServer() : manager.StartClient();
                        if (!started) throw new InvalidOperationException("NGO refused to start.");
                    }
                    if (manager == null || manager.ShutdownInProgress || !manager.IsListening) throw new InvalidOperationException("NGO disconnected during startup.");
                    if (mode == "server" || manager.IsConnectedClient)
                    {
                        StartWire(); success = true; pending = false; Emit("network.started", Status()); op.Complete(Status()); return;
                    }
                    if (scheduler.RealTime >= deadline) throw new TimeoutException("NGO connection timed out.");
                }, () => { pending = false; if (!success) Shutdown(); }));
            }
            catch { pending = false; Shutdown(); throw; }
        }

        private DynValue Stop()
        {
            if (CloudBusy) throw new InvalidOperationException("Wait for the cloud request or its cleanup before stopping.");
            if (CloudOwnsNetwork) return LeaveCloud();
            if (pending) throw new InvalidOperationException("Cancel the pending operation first.");
            if (!ownsSession && manager != null && manager.IsListening && !manager.ShutdownInProgress) throw new InvalidOperationException("Cannot stop a session owned by another system.");
            pending = true;
            var deadline = scheduler.RealTime + 15;
            try
            {
                Shutdown();
                return scheduler.Token(scheduler.CreateOperation(root, op =>
                {
                    if (manager != null && (manager.IsListening || manager.ShutdownInProgress))
                    {
                        if (scheduler.RealTime >= deadline) throw new TimeoutException("NGO shutdown timed out.");
                        return;
                    }
                    RestoreAdmission();
                    Emit("network.stopped", DynValue.True);
                    op.Complete(DynValue.True);
                }, () => pending = false));
            }
            catch { pending = false; throw; }
        }

        private void Shutdown()
        {
            var failures = new List<Exception>();
            void Release(Action action)
            {
                try { action(); }
                catch (Exception exception) { failures.Add(exception); }
            }
            Release(StopWire);
            Release(StopNetworkScenes);
            Release(() => { if (ownsSession && manager != null && manager.IsListening && !manager.ShutdownInProgress) manager.Shutdown(); });
            if (signedAdmission != null) ClearSignedAdmission();
            ownsSession = false; role = "offline";
            Release(entities.InvalidateNetworkEntities);
            observed.Clear(); ClearAdmissionPeers();
            Release(RestoreAdmission);
            if (failures.Count != 0) throw new AggregateException("NGO shutdown failed.", failures);
        }

        private DynValue Spawn(string key, Table options, bool loot = false, bool recipeProxy = false)
        {
            Server();
            if (!prefabs.TryGetValue(key, out var prefab)) throw new ArgumentException("Unknown registered network prefab.");
            ValidatePrefab(prefab);
            CheckDeploymentPrefab(prefab);
            if ((prefab.GetComponent<Characters.NetworkRecipeProxy>() != null) != recipeProxy) throw new InvalidOperationException("Use Network.Recipes.spawn for a recipe carrier.");
            if (prefab.GetComponent<Inventory.NetworkLoot>() != null && !loot) throw new InvalidOperationException("Use Network.Loot.spawn for a loot prefab.");
            var position = options.Get("position").IsNil() ? Vector3.zero : Vector(options.Get("position"));
            var rotation = options.Get("rotation").IsNil() ? Quaternion.identity : Rotation(options.Get("rotation"));
            var owner = options.Get("owner").IsNil() ? NetworkManager.ServerClientId : ParseId(options.Get("owner"));
            RequireClient(owner);
            var player = !options.Get("player").IsNil() && Boolean(options.Get("player"));
            if ((admissionEnabled || cloudGateEnabled) && prefab.GetComponent<UltimateCharacterLocomotion>() != null && (player || owner != NetworkManager.ServerClientId))
                throw new InvalidOperationException("Admission-gated UCC avatars must remain server-owned non-player objects; use Network.Control.assign.");
            if (prefab.GetComponent<UltimateCharacterLocomotion>() != null && !player && owner != NetworkManager.ServerClientId)
                throw new InvalidOperationException("NPC characters must remain server-owned.");
            if (player && (!manager.ConnectedClients.TryGetValue(owner, out var client) || client.PlayerObject != null)) throw new InvalidOperationException("Player requires a connected client without a PlayerObject.");
            // NGO must instantiate the authored prefab layout identically on every peer. No post-spawn component assembly.
            if (sceneChange != null || sceneFault) throw new InvalidOperationException("Wait for synchronized scene completion before spawning.");
            var map = options.Get("scene").IsNil() ? null : String(options.Get("scene"));
            if (map != null && (!networkScenes.Contains(map) || !loadedNetworkScenes.Contains(map) || !IsSceneLoaded(map))) throw new ArgumentException("Expected a loaded synchronized scene.");
            if (map != null && player) throw new ArgumentException("Player objects must persist across map changes.");
            var instance = Object.Instantiate(prefab, position, rotation);
            var obj = instance.GetComponent<NetworkObject>();
            try
            {
                if (map != null) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(instance, UnityEngine.SceneManagement.SceneManager.GetSceneByName(map));
                if (player) obj.SpawnAsPlayerObject(owner, false);
                else obj.SpawnWithOwnership(owner, map != null);
                if (!obj.IsSpawned) throw new InvalidOperationException("NGO did not spawn the object.");
                return Wrap(obj);
            }
            catch { if (obj != null && obj.IsSpawned) obj.Despawn(true); else Object.Destroy(instance); throw; }
        }

        private bool TryFind(ulong id, out NetworkObject value)
        {
            value = null;
            return manager != null && ownsSession && manager.IsListening && manager.SpawnManager != null && manager.SpawnManager.SpawnedObjects.TryGetValue(id, out value) && value != null && value.IsSpawned;
        }
        private NetworkObject Resolve(DynValue handle)
        {
            var record = entities.Resolve(handle);
            var obj = record.Object.GetComponent<NetworkObject>();
            if (obj == null || !TryFind(obj.NetworkObjectId, out var current) || current != obj) throw new ArgumentException("Expected a live network object root handle.");
            return obj;
        }
        private DynValue Wrap(NetworkObject obj)
        {
            if (observed.TryGetValue(obj.NetworkObjectId, out var existing) && existing.Object == obj && existing.Entity?.Alive == true) return existing.Entity.Handle;
            var handle = entities.Wrap(obj.gameObject);
            if (handle.IsNil()) throw new InvalidOperationException("Network object is owned by another entity registry.");
            var record = entities.Resolve(handle);
            if (obj.GetComponent<UltimateCharacterLocomotion>() != null) characters.Attach(record, null);
            if (existing != null && existing.Object == obj) { existing.Entity = record; }
            else { if (existing != null) Invalidate(existing); observed[obj.NetworkObjectId] = new Entry(obj, record); Emit("network.spawned", Info(obj)); }
            return handle;
        }
        private DynValue Info(NetworkObject obj)
        {
            if (obj == null || !obj.IsSpawned || !TryFind(obj.NetworkObjectId, out var current) || current != obj) return DynValue.Nil;
            var t = new Table(script);
            t.Set("id", Id(obj.NetworkObjectId)); t.Set("owner", Id(obj.OwnerClientId));
            t.Set("isOwner", DynValue.NewBoolean(obj.IsOwner)); t.Set("isPlayer", DynValue.NewBoolean(obj.IsPlayerObject));
            t.Set("isLocalPlayer", DynValue.NewBoolean(obj.IsLocalPlayer));
            t.Set("server", DynValue.NewBoolean(manager != null && manager.IsServer));
            var info = obj.GetComponent<Opsive.Shared.Networking.INetworkInfo>();
            if (info != null)
            {
                t.Set("uccAuthority", DynValue.NewBoolean(info.HasAuthority()));
                t.Set("uccLocalPlayer", DynValue.NewBoolean(info.IsLocalPlayer()));
                t.Set("uccServerAuthoritative", DynValue.NewBoolean(info.IsServerAuthoritative()));
            }
            return DynValue.NewTable(t);
        }
        private DynValue Status()
        {
            var t = new Table(script); t.Set("backend", DynValue.NewString("ngo")); t.Set("role", DynValue.NewString(role));
            t.Set("listening", DynValue.NewBoolean(manager != null && manager.IsListening));
            t.Set("connected", DynValue.NewBoolean(manager != null && manager.IsConnectedClient));
            t.Set("pending", DynValue.NewBoolean(pending || CloudBusy));
            t.Set("cloudSession", DynValue.NewBoolean(CloudOwnsNetwork)); t.Set("scriptReady", DynValue.NewBoolean(wireReady)); return DynValue.NewTable(t);
        }
        private DynValue List(IEnumerable<DynValue> values) { var t = new Table(script); var i = 0; foreach (var value in values) t.Set(++i, value); return DynValue.NewTable(t); }
        private bool AdmissionVisiblePeer(ulong id) => manager == null || !manager.IsServer || id == NetworkManager.ServerClientId || (!cloudGateEnabled && !recipeDirect && signedAdmission == null) || identities.ContainsKey(id) && readyPeers.Contains(id);
        private void Connected(ulong id)
        {
            if ((recipeDirect || signedAdmission != null) && manager != null && manager.IsServer && id != NetworkManager.ServerClientId && (!admitted.Contains(id) || !identities.ContainsKey(id)))
            {
                manager.DisconnectClient(id);
                return;
            }
            if (!AdmissionVisiblePeer(id)) return;
            PublishConnected(id);
        }
        private void PublishConnected(ulong id)
        {
            if ((cloudGateEnabled || recipeDirect || signedAdmission != null) && manager != null && manager.IsServer && id != NetworkManager.ServerClientId && !announcedCloudPeers.Add(id)) return;
            Emit("network.clientConnected", Id(id));
            if (wireScope != null) QueueRole("onClientConnected", Id(id), serverRoleScope ?? clientRoleScope ?? wireScope);
        }
        private void Disconnected(ulong id)
        {
            var announced = announcedCloudPeers.Remove(id);
            var publish = AdmissionVisiblePeer(id) || announced;
            RetainDisconnect(id);
            admitted.Remove(id); identities.Remove(id); cloudDeadlines.Remove(id); directDeadlines.Remove(id);
            if (publish) Emit("network.clientDisconnected", Id(id));
            if (wireScope != null)
            {
                DropWirePeer(id);
                if (publish) QueueRole("onClientDisconnected", Id(id), root);
            }
        }
        private void Emit(string name, DynValue data)
        {
            if (disposed) return;
            try { entities.Events.Emit("global:" + name, data); }
            catch (Exception ex) { if (!overflow) { overflow = true; log.Warning("Network event dropped: " + ex.Message); } }
        }
        private void Invalidate(Entry entry) { if (entry.Entity != null) entities.RequestDestroy(entry.Entity, false); }

        internal void Poll()
        {
            if (disposed) return;
            RestoreAdmission();
            PollCloud();
            FlushRoleLifecycle();
            PollCloudAdmission();
            PollWire();
            PollDirectAdmission();
            PollControl();
            PollHistory();
            PollReconnect();
            FlushRoleLifecycle();
            PollRoleTick();
            if (!ownsSession || cloudConnecting || (CloudOwnsNetwork && CloudBusy)) return;
            if (manager == null || !manager.IsListening || manager.ShutdownInProgress) { if (!pending) { Shutdown(); Emit("network.stopped", DynValue.True); } return; }
            if (manager.SpawnManager == null) return;
            foreach (var pair in observed.ToArray())
            {
                if (!TryFind(pair.Key, out var obj) || obj != pair.Value.Object)
                {
                    Invalidate(pair.Value); observed.Remove(pair.Key); Emit("network.despawned", Id(pair.Key));
                }
                else if (obj.OwnerClientId != pair.Value.Owner)
                {
                    pair.Value.Owner = obj.OwnerClientId; Emit("network.ownershipChanged", Info(obj));
                }
            }
            foreach (var obj in manager.SpawnManager.SpawnedObjects.Values.ToArray())
                if (obj != null && obj.IsSpawned && !observed.ContainsKey(obj.NetworkObjectId))
                {
                    observed.Add(obj.NetworkObjectId, new Entry(obj, null)); Emit("network.spawned", Info(obj));
                }
            PollRecipes();
            foreach (var entry in observed.Values) PollCharacter(entry);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            ClearSignedAdmission();
            RoleLifecycle = null;
            roleEvents.Clear();
            try { StopWire(); }
            catch (Exception exception) { log.Warning("Network wire shutdown: " + exception.Message); }
            if (CloudOwnsNetwork || cloudOperation != null || cloudRequestOwner == this)
            {
                _ = DisposeCloudThenNative();
                return;
            }
            DisposeNative();
        }

        private void RestoreManagerConfiguration()
        {
            try { RestoreAdmission(); }
            finally
            {
                if (recycleConfigured && !ownedManager && manager != null && manager.NetworkConfig != null)
                {
                    if (!manager.NetworkConfig.RecycleNetworkIds) manager.NetworkConfig.RecycleNetworkIds = previousRecycleNetworkIds;
                    if (manager.NetworkConfig.ProtocolVersion == RecipePresentationProtocolVersion) manager.NetworkConfig.ProtocolVersion = previousProtocolVersion;
                }
                recycleConfigured = false;
            }
        }

        private void DisposeNative()
        {
            var failures = new List<Exception>();
            void Release(Action action)
            {
                try { action(); }
                catch (Exception exception) { failures.Add(exception); }
            }
            Release(Shutdown);
            var native = manager;
            if (native != null)
            {
                Release(() => native.OnClientConnectedCallback -= Connected);
                Release(() => native.OnClientDisconnectCallback -= Disconnected);
                if (native.IsListening || native.ShutdownInProgress)
                {
                    GameObject cleanup = null;
                    try
                    {
                        cleanup = new GameObject("Horizen NGO Shutdown Cleanup");
                        Object.DontDestroyOnLoad(cleanup);
                        cleanup.AddComponent<NetworkShutdownCleanup>().Begin(native, registered.ToArray(), prefabScope, ownedManager, RestoreManagerConfiguration, nativeReservation);
                    }
                    catch (Exception exception)
                    {
                        failures.Add(exception);
                        NativeNetworkReservation.Quarantine(nativeReservation, prefabScope);
                        if (cleanup != null) Object.Destroy(cleanup);
                    }
                }
                else
                {
                    Release(RestoreManagerConfiguration);
                    // Native prefab registration must be removed before its Addressables leases are released.
                    var unregistered = true;
                    foreach (var prefab in registered)
                    {
                        if (prefab == null) continue;
                        try { native.RemoveNetworkPrefab(prefab); }
                        catch (Exception exception) { failures.Add(exception); unregistered = false; }
                    }
                    if (unregistered)
                    {
                        Release(prefabScope.Dispose);
                        if (ownedManager) Release(() => Object.Destroy(native.gameObject));
                        NativeNetworkReservation.Release(nativeReservation, ownedManager ? native : null);
                    }
                    else NativeNetworkReservation.Quarantine(nativeReservation, prefabScope);
                }
            }
            else
            {
                Release(prefabScope.Dispose);
                NativeNetworkReservation.Release(nativeReservation);
            }
            registered.Clear(); prefabs.Clear();
            if (failures.Count != 0) throw new AggregateException("Network disposal failed.", failures);
        }
        private sealed class Entry
        {
            internal readonly NetworkObject Object;
            internal EntityRecord Entity;
            internal ulong Owner;
            internal string PublicSnapshot, PrivateSnapshot;
            internal double NextSnapshotPoll;
            internal Entry(NetworkObject value, EntityRecord entity) { Object = value; Entity = entity; Owner = value.OwnerClientId; }
        }
    }
}
