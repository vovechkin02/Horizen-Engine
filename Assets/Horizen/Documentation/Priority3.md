# Priority 3 — Multiplayer infrastructure and authority

## Scope

Version 0.19.3 extends the Priority 2 archive. All delivered changes are inside Assets/Horizen. The existing native GreedyVox UCC integration, NGO and Unity Multiplayer Services are retained. This pass implements opt-in build-scene synchronization, direct-session admission, server-owned avatar assignments, replicated stack pickups, client variable-cache recovery, and a stricter editor migration readiness check. It does not make owner-authoritative vendor RPCs secure or replace the vendor replication protocol.

## Synchronized maps

Before starting or joining an NGO session, configure the same list of unique enabled build scene names on all peers. This explicitly enables native NGO scene management. Omit configuration to retain the old behavior; configure an empty list to disable the opt-in. Build maps must not be loaded before startup. Keep the bootstrap scene and its manager present; Addressable offline scenes are not supported by this path.

```lua
Network.Scenes.configure({"ArenaA", "ArenaB"})
await(Network.startHost({port = 7777}))
await(Network.Scenes.transition("ArenaA"))
local guard = Network.Characters.spawn("guard", {scene = "ArenaA"})
await(Network.Scenes.transition("ArenaB"))
await(Network.Scenes.unload("ArenaB"))
await(Network.stop())
await(Network.Scenes.cleanup())
```

Register the character prefab before the session, as in Stage 12. Map-bound spawned objects use NGO's destroy-with-scene setting. Native player objects stay outside map-owned scenes. `Network.Scenes.load(name)` loads an additive map, `unload(name)` unloads a managed map, and `transition(name)` loads a new map before unloading the previous transition-selected map. These are server-only, asynchronous and exclusive. They wait for NGO completion events, rather than merely Unity local scene loading. `getConfigured()`, `getLoaded()` and `getStatus()` report local scene names and server transition status; the `map` property is a server-side selection, not an automatically replicated global active scene. `network.sceneCompleted` carries name, loaded, success and timedOut client IDs. Timed-out/cancelled native operations fail closed until the session stops. Keep local addressable scene operations separate. Native scene callbacks may still report a scene after a cancellation; stop the session and use cleanup before starting another. If cleanup itself is cancelled, await native completion before retrying. Explicitly unload before shutdown where possible. The engine does not automatically set Unity's active scene or create Stage 4 Addressable scene scopes for build maps. Do not use single-scene unloading of the bootstrap.

## Direct admission

```lua
-- Server: supply independently distributed, unpredictable one-use tickets.
Network.Admission.configure({tickets = {ticketA, ticketB}, maxClients = 2})
await(Network.startHost({port = 7777}))
-- Client (separate process): same transport and scene configuration.
await(Network.startClient({address = "127.0.0.1", port = 7777, ticket = ticketA}))
```

Tickets are 24–128 printable non-space ASCII characters. Generate high-entropy tickets outside gameplay scripts and deliver them securely; do not hardcode real tickets in public builds. The server stores SHA-256 digests and consumes each ticket before accepting the NGO connection. A failed handshake can consume a ticket. The host is not counted against maxClients. Admission rejects new remote connections during a pending/faulted scene operation. `Network.Admission.getStatus()` exposes only counts; `disable()` clears configuration while idle. Tickets must be configured again for a new roster. The callback does not execute Lua and does not automatically spawn PlayerObjects. Existing native approval callbacks are not overridden. This is **trusted LAN/test admission**, not cryptographic transport authentication: NGO connection data is not automatically encrypted by this feature. Do not transmit credentials over untrusted transports. UGS membership is not inferred from client-provided claims; disable this direct admission configuration before using MPS. Verified Unity Authentication player ID binding, secure backend-issued tickets, encrypted transport and MPS membership enforcement are still required for an Internet-facing game.

## Server-owned avatar control

```lua
-- Server: authored initialized AI/Lua UCC prefab, ScriptMovementAbility, native replication monitors.
local avatar = Network.Characters.spawn("guard", {})
-- Wait for readiness, including the native look source.
Network.Control.assign(clientId, avatar)
-- Client: after the local grant arrives, sample input periodically (at most 20 Hz).
local actor = Network.Control.getLocal()
if actor then Network.Control.move(0, 1) end
-- Server: release assignment before despawning/reassigning.
Network.Control.revoke(clientId)
```

Native ownership stays on the server. The grant is scoped to one connected, ready peer and one visible live avatar. The client sends normalized horizontal/forward input, not a position, target actor ID or damage value. The server checks sender ID, grant generation, monotonic sequence, avatar authority and visibility, configured native movement ability, health, input bounds and rate. Input expires after 350 ms; scene synchronization, death, visibility loss, disconnect and revocation stop or revoke control. AI behavior authority is denied while assigned. Revoke and assign to a different ready peer to transfer logical control. This does not change UCC NetworkObject ownership or native PlayerObject semantics. Server games should not run competing scripted locomotion on an assigned avatar. The remote camera and aim/rotation integration, prediction/reconciliation, native remote-owned player mutation and native UCC ownership handoff remain outstanding.

The Stage 13 RPC context adds `context:getControlledCharacter()` for server handlers. It resolves the **current** server assignment of the native sender, not a client-supplied ID. Use it to implement game-specific requests such as reload, equip or fire, with server-side rules and cooldowns. There is deliberately no arbitrary client-callable damage, teleport or inventory mutation endpoint. Revalidate the assignment after an awaited operation. Vendor RPCs are still an independent attack surface.

## Networked loot

Author a prefab with NetworkObject, the new NetworkLoot component and suitable visual/transform components. It must not contain a competing automatic UCC ObjectPickup. Register the same prefab on each peer. The server sets native NGO variables for item ID and quantity; a late joiner observes the current stack. This is a single canonical stack-only ItemType, not a runtime item definition, equipped weapon or action-state serializer. Use the same native collection on all participating avatars. No client callback can collect automatically.

```lua
await(Network.registerPrefab("loot", "network/prefabs/priority3-loot"))
-- After starting the session:
local pickup = Network.Loot.spawn("loot", 7001, 4, {scene = "ArenaA"})
local info = Network.Loot.get(pickup)
local collected = Network.Loot.collect(avatar, pickup, 3)
local dropped = Network.Loot.drop(avatar, "loot", 7001, 1, {scene = "ArenaA"})
```

`getAll()` returns visible live loot handles; `get()` returns itemId, amount and network ID. `collect` checks range, native authority, inventory definition and capacity, adds through native inventory, subtracts the actual collected amount and despawns an empty pickup. `drop` accepts only canonical stack definitions and a position within five metres; it creates the network pickup and removes the requested quantity, with best-effort rollback on native failure. This is not transactional against arbitrary third-party native callbacks. A generic `Network.spawn` cannot instantiate a loot prefab, and its ownership cannot be changed. Native pickup triggers, equipment/module state transfer, runtime definitions, grenade/projectile replication and cross-collection compatibility remain outside this pass.

## Variable cache recovery

`await(Network.Variables.resync())` is client-only and returns the number of visible variables. It requests a bounded snapshot from the current server after the Lua handshake. The server filters owner-only and object visibility permissions. A begin/count, tagged entries and end/count sequence is staged independently of the current cache. Only a complete validated snapshot replaces the cache and removes stale values. Partial snapshots fail or time out; retry after the rate-limit interval (three seconds client-side). Changes and `network.variablesResynced` are deferred events. Ordinary variable replication remains reliable sequenced. This feature does not restore native UCC state, implement automatic reconnect recovery or client-written prediction variables. Use identical updated builds; legacy peers do not understand the added message kinds.

## Photon migration and qualification

Run **Horizen > Networking > Audit Photon Dependencies**, then **Check NGO-only Player Readiness**. The new read-only check reports legacy directories/symbols, player compilation assembly/precompiled references, build-scene dependency closure and resolved vendor integration. Review the full migration audit and Addressables dependency closure separately. Use the existing explicit vendor embedding preparation only after a backup and source review. The archive cannot delete Photon assets, change external package manifests, patch all vendor RPCs or certify the actual project's dependencies. A static readiness pass is not a successful standalone build or security audit.

Re-run **Horizen > Setup Sample Game** to create `Priority3MapA`, `Priority3MapB` as enabled build scenes and register `network/prefabs/priority3-loot`. Stage 4 scenes remain Addressable-only. Run `PriorityThreeRuntimeTests` and `PriorityThreeNetworkTests` alongside earlier tests. Use `network_priority3_qualification.lua` with identical standalone builds: run its host and client functions in independent processes with a fresh shared test ticket, check rejected/reused tickets separately, late-join scene/loot visibility, variable snapshot filtering, scene transition and shutdown. Use an actual authored UCC prefab to qualify control assignment, expiry, revocation, logical control handoff, stack collection/drop, disconnect and AI exclusion. The generic host test does not qualify native UCC gameplay. Unity compilation, native NGO, MPS, UCC and IL2CPP tests were not run in the archive-building environment.

## Remaining Priority 3 work

- Secure verified UGS player-to-NGO ID mapping, membership enforcement, production connection authorization and vendor RPC hardening.
- Native remote-owned player authoritative simulation, safe actual UCC ownership transfer, full client input/camera/aim, prediction and reconciliation.
- Native character construction with deterministic network prefab layouts, complete late-join native character reconstruction, runtime definition synchronization, full physical equipment, projectile and pooled object replication.
- Host migration and state recovery, automatic reconnect snapshots, synchronized Addressable scenes and Stage 4 scene-scope integration.
- Complete Photon removal outside Assets/Horizen and standalone qualification.

Priority 3 is a partial completion pass. The above limits are intentional fail-closed boundaries rather than simulated parity.
