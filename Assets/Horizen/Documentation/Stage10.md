# Stage 10 — NGO integration refactoring and Photon removal preparation

## Scope

Stage 10 introduces the Unity Netcode for GameObjects (NGO) lifecycle bridge. Horizen does not call PUN, Photon Realtime or Behavior Designer. The previously supplied GreedyVox UCC integration is retained as the native character replication implementation; the engine does not invent a second UCC replication protocol. The archive contains only `Assets/Horizen` and therefore cannot itself delete external packages, change project-wide defines, or rewrite existing vendor prefabs. The editor migration commands described below are opt-in actions. Full project-wide Photon removal and replication qualification remain required.

### Inspected repository baseline

Repository: https://github.com/vovechkin02/Horizen-Engine/tree/3e71093811aadfde62387bc3ad0ce0365026dd20.

- `Packages/manifest.json` declares `com.greedyvox.ucc3u6ngo` from its Git repository. The checked-in package cache at `Library/PackageCache/com.greedyvox.ucc3u6ngo@939d3f8124b6` is version 1.0.3 and declares NGO 2.3.1, Opsive Shared 2.1.0 and UCC 3.3.3. The project's embedded UCC source is 3.3.9. Exact installed/resolved package versions must be confirmed in Unity before building.
- GreedyVox runtime/editor assembly definitions use GUID references. Neither of the known PUN add-on GUIDs (`2f8496e454d2ffc43bb37ceda750b181`, `084d0fc5920cefa4cad0ab50e26eee71`) occurs in the inspected GreedyVox runtime, editor or test assembly definitions. This does not prove the absence of all indirect dependencies or serialized references.
- `NetCodeInfo` implements `Opsive.Shared.Networking.INetworkInfo` using native NGO owner/server/local-player information. `NetCodeCharacter` implements native `INetworkCharacter` and `INetworkCharacterInventory`. The transform, animation, look, health, attribute and respawn monitors implement the native replication paths. These components, rather than the PUN equivalents, are required for UCC prefab registration.
- `NetCodeManager.Start` subscribes to the client disconnect callback and exits Play Mode or quits the standalone application when a client disconnects. The supplied opt-in migration tool patches this exact branch to log the disconnect instead. It does not remove the separate general `Quit` helper or rewrite uninspected vendor code.
- The package's transform and animation monitors construct owner-specific message registrations during spawn. Consequently UCC character and player ownership transfer is not exposed until those monitor lifecycles have been refactored and tested. Generic non-player NGO objects can transfer ownership using NGO.
- `Assets/Photon` and `Assets/Opsive/UltimateCharacterController/Add-Ons/Multiplayer/PhotonPUN` exist in the inspected repository. `ProjectSettings/ProjectSettings.asset` contains Photon and PUN defines, alongside generic `ULTIMATE_CHARACTER_CONTROLLER_MULTIPLAYER`. The latter must remain. `ULTIMATE_CHARACTER_CONTROLLER_MULTIPLAYER_BD_AI` is not needed for the planned Unity Behavior implementation.

## Runtime architecture

`NetworkService` owns one explicit client/server/host session, using `NetworkManager`, `UnityTransport`, and NGO's native spawned object registry. It does not create an online room, lobby, Relay allocation or authentication token. The direct transport path is for LAN/localhost qualification and is intentionally unauthenticated; do not expose the default sample transport publicly. The later Unity Multiplayer Services integration should configure authenticated sessions and Relay before starting NGO, rather than introducing Photon rooms.

`NetworkAuthority` distinguishes NGO-managed native objects from local engine-owned entities, including descendants. `NetworkPrefabValidation` validates the authored layout and required GreedyVox monitors. `NetworkShutdownCleanup` retains Addressable prefab leases until NGO has stopped, independently of the Lua VM. Scene loading through the local scene API is rejected during an active network session; network-aware scene synchronization is later work. Network operations are game-owned, not owned by a scene or an individual Lua component. All native callbacks are queued to the existing deferred event bus. IDs are canonical decimal **strings**, because Lua numbers cannot exactly represent every unsigned 64-bit NGO identity.

### Native prefab preparation

Use the supplied GreedyVox editor setup on an authored character prefab, not a runtime-added NetworkObject on an arbitrary clone. Ensure the root has one NetworkObject, the native UCC locomotion and a compatible AnimatorMonitor, plus `NetCodeInfo`, `NetCodeCharacter`, `NetCodeCharacterTransformMonitor`, `NetCodeCharacterAnimatorMonitor`, `NetCodeLookSource`, and `NetCodeEvent`. Include health, attribute and respawn monitors where the corresponding native components exist. The prefab must not contain missing scripts or Photon components. A character with network monitors also needs an authored `NetCodeManager` and assigned network settings (the monitors depend on its sync events). Other native dependencies such as pooling, projectile/pickup configuration, player input and camera hooks still require the vendor's setup and qualification. Use **Horizen > Networking > Validate Selected Network Prefab** before registering an Addressable prefab. This validates the component contract, not the correctness of all replication behavior.

All peers must use matching prefab assets/hashes and NetworkBehaviour layouts, and register the same Addressable prefabs **before** connecting. Do not mutate the network prefab layout at runtime. The direct manager created by Horizen has `ForceSamePrefabs` enabled, scene management disabled and uses Unity Transport. An existing idle native manager can be configured instead; it must have a valid transport, and the game must not separately start it or change its configuration while Horizen owns the session. Existing authored player prefabs are validated on startup. The bridge disables NGO ID recycling for its configured manager. Network IDs are still session-local, not save-game IDs.

## Lua API

| API | Description |
| --- | --- |
| `Network.getBackend()` | `ngo` |
| `Network.getStatus()` | `{backend, role, listening, connected, pending}` |
| `Network.configure()` | In Play Mode, use an idle native singleton or create a persistent NetworkManager and UnityTransport. |
| `await(Network.registerPrefab(key, address))` | Load, validate and register an Addressable prefab before networking starts. Retain the lease through shutdown. |
| `Network.getPrefabs()` | Array of registered Lua prefab keys. |
| `await(Network.startHost(options))` | Start direct NGO host and await local connection. |
| `await(Network.startServer(options))` | Start dedicated NGO server. |
| `await(Network.startClient(options))` | Start direct NGO client and await connection or timeout. |
| `await(Network.stop())` | Shut down owned session and await native stop. |
| `Network.getLocalClientId()` | Local ID string when listening; otherwise nil. |
| `Network.getClients()` | Server-only array of connected client ID strings. |
| `Network.getPlayer(clientId)` | Server-only PlayerObject handle or nil. |
| `Network.getLocalPlayer()` | Local PlayerObject handle or nil, if assigned. |
| `Network.spawn(key, options)` | Server-only spawn from registered prefab; returns entity handle, automatically attaches character bindings for UCC roots. |
| `Network.find(id)` | Resolve a currently spawned object by native network ID; returns its entity handle or nil. |
| `Network.getObjects()` | Locally visible spawned object handles. |
| `Network.getInfo(entity)` | `{id, owner, isOwner, isPlayer, isLocalPlayer, server, uccAuthority?, uccLocalPlayer?, uccServerAuthoritative?}` or nil. |
| `Network.despawn(entity)` | Server-only native Despawn(true); root network handle required. |
| `Network.changeOwnership(entity, clientId)` | Server-only for ordinary non-player, non-UCC network objects. |
| `Network.removeOwnership(entity)` | Return ordinary object ownership to server. |
| `Network.disconnectClient(clientId)` | Server-only disconnect a connected remote client. |

Start options: `address` (default `127.0.0.1`), `listenAddress` (default `127.0.0.1`), `port` (default 7777), `timeout` (seconds, default 15, maximum 120). Only one pending operation at a time. Cancel an unfinished startup operation via `Task.cancel`; it shuts down the owned attempt. Stop is game-owned and waits up to 15 seconds. Start/stop errors are surfaced as scheduler errors, not simulated success. An existing external session cannot be adopted or stopped by Horizen. A dedicated server has no connected local client.

Spawn options: `position`, `rotation`, `owner` (canonical native client ID, default server `"0"`), `player` (whether this is a PlayerObject). Player spawn requires a connected client without an existing PlayerObject. NPC UCC roots must be server-owned. `Network.spawn` uses native NGO spawn methods, not Addressables.Instantiate or ordinary `Entity.spawn`. Registered assets remain available for remote spawn and late join for the VM lifetime, including between connections. Normal session stop does not unregister prefabs. To change the catalog, stop first; to remove previously registered assets, restart the VM. Prefab registration can be cancelled while loading. No network-object destruction or authority migration is performed by a local entity scope.

```lua
-- Execute on both host and client before starting their connection.
Network.configure()
await(Network.registerPrefab("sample", "network/prefabs/sample"))

-- Host only; use startClient with the same registration on the other peer.
await(Network.startHost({port = 7777}))
local object = Network.spawn("sample", {position = Vector3.new(0, 1, 0)})
local identity = Network.getInfo(object)
assert(identity.owner == "0")
assert(Network.find(identity.id) == object)
Network.despawn(object)
await(Network.stop())
```

### Events

Use `Events.on` before starting the session. `network.started` receives a status snapshot, `network.stopped` receives true, `network.clientConnected` and `network.clientDisconnected` receive the native client ID string, `network.spawned` and `network.ownershipChanged` receive an info snapshot, and `network.despawned` receives the network ID string. Spawn/ownership/despawn events are reconciled once per engine update; changes that occur entirely between polls may not be observed. Events are not synchronous callbacks and do not execute inside NGO's message processing. As with earlier stages, startup defers event dispatch until `main` returns. A disconnect is not an instruction to exit the game. During shutdown, await `Network.stop()` before explicitly transitioning scenes or requesting application quit.

### Authority boundary

Native NGO spawn, despawn and supported ownership changes are server-only. Generic Lua entity mutation, transform writes, component mutation, physics writes, character controls, animation mutation and local destruction are rejected for network objects. Ordinary entity, character and camera instantiation reject network prefabs. Read-only queries and scoped scripts/events can still be used. The full UCC server/client mutation and validated command replication path is **not** implemented yet: native vendor RPCs and message handlers require separate trust/authority review before exposing movement, combat, inventory, player possession or AI mutation over Lua in multiplayer. Native vendor code is not made secure merely by guarding Lua. Do not deploy the unqualified integration to untrusted public clients.

## Optional migration commands (Unity Editor)

These commands are provided inside `Assets/Horizen/Editor`, but their explicitly requested actions may modify other project directories. Extracting this archive does not perform those changes.

1. Commit or back up the entire project. Run **Horizen > Networking > Audit Photon Dependencies**. The report is `Library/Horizen/NetworkMigrationAudit.txt`. It scans compiled assembly references, source candidates and direct serialized dependencies. It is a candidate report, not an exhaustive compiler or reference proof; auto-referenced assemblies and comments can produce false positives. Inactive conditional source, dynamically loaded types, binary assets and scenes not covered by the scan still need manual inspection.
2. Run **Horizen > Networking > Prepare Embedded NGO Integration**. It resolves the installed GreedyVox 1.0.3 package, copies it to `Packages/com.greedyvox.ucc3u6ngo` with existing metadata intact and replaces only the inspected client-disconnect quit block. It refuses an unexpected revision or existing embedded copy. Reopen Unity and verify package resolution. This avoids editing `Library/PackageCache`, whose contents can be regenerated. No PUN assembly is added to the Horizen runtime. For a previously embedded package, apply the documented patch manually: in `Runtime/Scripts/NetCodeManager.cs`, replace the `else` branch's conditional Editor/application quit in the client disconnect callback with a disconnect log/event; retain the rest of the handler.
3. Convert PUN prefabs and scene objects to native NGO counterparts (character, animation/transform/look, state, health, attributes, respawn, item pickups, projectiles, moving platforms and object pooling). Remove PUN-only demo content or move it outside the project. Preserve UCC native interfaces and the NGO monitors. Replace the PUN spawn manager, state manager, object pool, and network-specific objects with the existing corresponding GreedyVox components. Audit all remaining source/assembly references, including GUID references and optional editor integrations. Do not delete PUN assets while anything still references their scripts.
4. When references have been migrated, move the PUN add-on directory and `Assets/Photon` outside the Unity project (keep a backup; include folder `.meta` files). Remove any remaining Photon package dependencies from the project if present. Then run **Horizen > Networking > Set NGO-only Symbols for Selected Target** for each relevant target. This explicitly removes `PHOTON_*`, `PUN_*` and the Behavior Designer multiplayer symbol and preserves/adds `ULTIMATE_CHARACTER_CONTROLLER_MULTIPLAYER`. Inspect remaining build targets and vendor-generated symbols. Run the audit again. The generic UCC multiplayer define is required independently of Photon.
5. Recompile after removal and qualify all vendor networking paths. Behavior Designer task conversion is a later stage; leave the reference packages available until the Unity Behavior migration is complete. Do not enable the optional GreedyVox Behavior Designer AI path.

## Verification and remaining work

Run **Horizen > Setup Sample Game** to generate `network/prefabs/sample`, an ordinary NGO prefab with NetworkObject and NetworkTransform. The default sample stays offline. New tests: `StageTenRuntimeTests` (offline API and exact 64-bit IDs) and `StageTenNetworkTests` (actual local NGO host, prefab validation, native spawn/despawn and cleanup). The test binds localhost UDP port 18777; make sure it is free. The archive was not compiled or executed in Unity. C# delimiter scans, Lua parser checks and archive validation are not native test results.

Required qualification: actual Unity compile with the installed GreedyVox and NGO package; local host test; host/client and dedicated-server/client runs in separate processes, join/disconnect/rejoin, prefab identity, UCC native owner/server behavior, transforms, animator, look, inventory, health, respawning and object pooling. Confirm disconnect no longer quits the player after applying the patch. Verify no Photon runtime DLLs/assembly references/missing scripts after project migration. Audit vendor RPC sender checks, message routing, authoritative health/inventory writes, and ownership changes. Online Unity Multiplayer Services authentication, rooms/sessions, Relay, connection approval, synchronized network scenes, user-defined Lua replication/messages, and multiplayer gameplay authority remain later work. No live online service or Photon migration completion is claimed by this archive.

Native API references: https://mp-docs.dl.it.unity3d.com/netcode/2.3.2/basics/object-spawning/ and https://docs.unity.cn/Packages/com.unity.netcode.gameobjects%402.3/api/Unity.Netcode.NetworkManager.html.
