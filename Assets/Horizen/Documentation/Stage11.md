# Stage 11 — Unity Multiplayer Services and session management

## Installation and service configuration

This stage adds a direct, typed integration with Unity Gaming Services (UGS), using the Multiplayer Services (MPS) Sessions API, Authentication, Services Core, Unity Netcode for GameObjects (NGO) and Unity Transport. It does not implement an independent Lobby/Relay protocol or a second gameplay networking backend. No Photon API is introduced. Stage 10 vendor migration remains required if the project still has Photon dependencies.

**Before importing:** add `com.unity.services.multiplayer` version `1.1.2` in Unity Package Manager using **Add package by name** (or add that entry to your project's manifest). This is the documented API baseline selected for the existing NGO integration; validate the resulting package lock and compatibility with your actual Unity version. Do not install separate legacy Lobby, Relay or Matchmaker packages alongside the unified MPS SDK. Services Core and Authentication must resolve as dependencies. The archive stays inside `Assets/Horizen` and does not edit the manifest, project settings, or vendor packages. The runtime assembly references the SDK, so it will not compile if the required packages are absent. Later SDK versions may need API migration and qualification.

For cloud operation, link the Unity project to your Unity Cloud project, select the intended environment and configure Authentication, Lobby, Relay and (if using queue matchmaking) Matchmaker. Authentication uses the SDK's anonymous sign-in and cached session token; no secrets, access tokens or service account credentials are exposed to Lua. Authentication profiles allow independent test accounts. Do not embed passwords or user join codes in production logs. The ordinary sample/test suite does not call InitializeAsync or contact live services; the cloud qualification test is explicit.

Sources used for API verification:
- https://docs.unity3d.com/Packages/com.unity.services.multiplayer@1.1/api/Unity.Services.Multiplayer.IMultiplayerService.html
- https://docs.unity.cn/Packages/com.unity.services.multiplayer@1.1/api/Unity.Services.Multiplayer.SessionProperty.html
- https://docs.unity.com/en-us/mps-sdk/create-session
- https://docs.unity.com/en-us/mps-sdk/join-session
- https://docs.unity.com/en-us/mps-sdk/session-op-host
- https://docs.unity.com/en-us/mps-sdk/manage-session-network-connection
- https://docs.unity.com/en-us/mps-sdk/matchmake-lobby
- https://docs.unity.com/en-us/mps-sdk/adv-matchmaking

## Lua API

The existing `Network.configure`, `registerPrefab`, direct `startHost`, `startServer`, `startClient`, `stop`, `spawn`, `despawn`, identity and owner APIs remain available. `Network.getBackend()` remains `ngo`. `Network.getStatus()` adds `cloudSession` and reports a pending cloud request or cleanup. `Network.Rooms` and `Network.Sessions` are aliases for the same module. All module methods use dot syntax. Async methods return Horizen operation tokens and must be awaited in a scheduled Lua coroutine.

| API | Contract |
| --- | --- |
| `await(Network.initialize([options]))` | Initialize UGS once; options `environment`, `profile` selected before SDK initialization. Returns auth status. |
| `Network.Auth.getStatus()` | `{initialized,signedIn,authorized,playerId,environment}`. Environment nil if default/externally initialized. |
| `await(Network.Auth.signInAnonymously())` | Anonymous sign-in or reuse an authorized session. |
| `Network.Auth.signOut()` | Sign out locally after all networking and active SDK sessions are stopped; preserves cached anonymous identity. |
| `await(Network.Rooms.create(options))` | Create a Relay-backed session and start native NGO host. |
| `await(Network.Rooms.createOrJoin(id,options))` | Join the specified ID or create a session using the native MPS operation. |
| `await(Network.Rooms.join(id[,options]))` | Join by session ID; optional `password`. |
| `await(Network.Rooms.joinByCode(code[,options]))` | Join using the session join code, not a raw Relay allocation code. |
| `await(Network.Rooms.find([options]))` | Query public discoverable sessions; `count` (1–100), `skip`, `gameMode` filter. Results are snapshots. |
| `Network.Rooms.getCurrent()` | Current membership snapshot or nil. A disconnected membership may still exist. |
| `Network.Rooms.getLastSessionId()` | Last session ID retained in this VM, not persisted. |
| `await(Network.Rooms.getJoinedIds())` | SDK list of IDs the authenticated user is still a member of. |
| `await(Network.Rooms.reconnect(id))` | Native reconnect for retained membership, after the local NGO transport stops; also works from a fresh VM if the SDK accepts the membership. |
| `await(Network.Rooms.refresh())` | Refresh current membership from the backend. |
| `await(Network.Rooms.leave())` / `await(Network.stop())` | Leave cloud membership and shut down NGO. `Network.stop` still handles direct sessions. |
| `await(Network.Rooms.delete())` | Host-only deletion and shutdown. |
| `Network.Rooms.getPlayers()` | Member UGS IDs and visible player property snapshots. |
| `await(Network.Rooms.setProperty(key,value[,visibility]))` | Host-only metadata update; nil deletes. `gameMode` uses public string index 1. |
| `await(Network.Rooms.update(options))` | Host-only name, private and locked changes. Capacity is fixed at allocation time. |
| `await(Network.Rooms.setPlayerProperty(key,value[,visibility]))` | Save current member metadata; nil deletes. |
| `await(Network.Rooms.kick(playerId))` | Host-only SDK membership removal. This is not a guarantee of immediate NGO disconnection; authoritative gameplay enforcement is future work. |
| `await(Network.Matchmaking.quickJoin(options))` | Search public sessions using indexed gameMode and open slots; optional `createIfMissing=true`. Alias `Network.Rooms.quickJoin`. |
| `await(Network.Matchmaking.search(options))` | Use configured Unity Matchmaker queue, optional scalar `attributes`, and Relay session options. Queue must support this topology. |
| `Network.Matchmaking.cancel()` | Cancel pending queue matchmaking (SDK CancellationToken); returns false if none. `Task.cancel(token)` also works. |

Create options: `name` (default Horizen Game, <=64 chars), `maxPlayers` (2–100, includes host), `private`, `locked`, `password` (optional 8–64 characters), `region` (optional Relay region ID), `transport` (only relay), `properties` (string-keyed public string values), `gameMode` (public indexed property). `gameMode` must not also be provided under `properties`. Quick join accepts `searchTimeout` (1–30 seconds) and `createIfMissing` (default false). Queue search requires `queue` and accepts `attributes` as string, number or boolean values. Property visibility is `public`, `member` (default for updates), or `private`. SDK-side quotas and errors also apply. Player metadata is distinct from authoritative gameplay state.

Session snapshots contain `id`, `joinCode`, `name`, `maxPlayers`, `playerCount`, `isHost`, `hostId`, `private`, `locked`, `connected`, `state`, `properties`, `players`. Query snapshots include `id`, `name`, `maxPlayers`, `availableSlots`, `locked`, `hasPassword`, and visible `properties`; they never reveal private join codes/passwords. UGS IDs are strings and are NOT the same as NGO client IDs. Do not pass UGS player IDs to Network.spawn or Network.disconnectClient. Stage 12+ must establish a verified mapping between authenticated identity and NGO client identity before authorization of gameplay requests.

## Example: host and client

Register identical authored NetworkObject prefabs on both peers before opening the session. Use game-supplied Addressables or the Stage 10 test prefab. Do not start NGO manually after the SDK creates a Relay session: MPS owns startup.

```lua
await(Network.initialize({environment = "development", profile = "host"}))
local auth = await(Network.Auth.signInAnonymously())
Network.configure()
await(Network.registerPrefab("sample", "network/prefabs/sample"))
local room = await(Network.Rooms.create({
    name = "Arena", maxPlayers = 4, private = false,
    gameMode = "deathmatch", properties = {map = "arena_01"}
}))
-- Display room.joinCode in your game UI for invited players.
local object = Network.spawn("sample")
await(Network.Rooms.setProperty("map", "arena_02", "public"))
await(Network.Rooms.leave())
```

On another process, use a different profile (before UGS initialization) and the same environment and prefab registrations:

```lua
await(Network.initialize({environment = "development", profile = "client"}))
await(Network.Auth.signInAnonymously())
Network.configure()
await(Network.registerPrefab("sample", "network/prefabs/sample"))
local rooms = await(Network.Rooms.find({gameMode = "deathmatch", count = 20}))
if #rooms > 0 then
    local room = await(Network.Rooms.join(rooms[1].id))
    await(Network.Rooms.setPlayerProperty("ready", "true"))
    -- Later, on user request:
    await(Network.stop())
end
```

## Lifecycle, errors and events

There is one SDK request at a time per process. A static reservation prevents overlapping cloud sessions across VMs; direct NGO start, prefab registration and local scene changes cannot race with a cloud connection. Cloud operations complete only when the MPS task and corresponding NGO connection/shutdown have completed. A failed create/join drains the native SDK task and attempts to leave any session created by that request. The Lua timeout is 60 seconds; cancellation of most MPS 1.1 requests cannot abort the underlying request, and the bridge stays busy until it finishes and cleanup completes. Queue matchmaking additionally uses the native cancellation token. Cancellation of metadata writes or leave does not undo any service-side effect that already committed. If service cleanup fails after obtaining a session, the retained membership can be retried via leave; if the whole game is destroyed, shutdown is best-effort and recovery may require reconnecting/leaving on the next launch. Application termination cannot guarantee completion of outstanding HTTP requests. Sign-out is explicit; VM shutdown does not destroy the cached identity.

`Events.on("network.sessionJoined", callback)` receives a membership snapshot; `network.sessionLeft` receives the last session ID after a completed leave/delete; `network.sessionChanged` receives the latest observed visible metadata, membership and connection state; `network.authChanged` receives auth status. State comparison is sampled twice per second against the SDK's local cache, without repeated HTTP polling, and may coalesce transient changes. `Rooms.refresh` explicitly requests backend state. Native Stage 10 network lifecycle events remain available. Use `network.clientConnected` / `network.clientDisconnected` for NGO transport events, not UGS player identity. The session bridge does not yet enforce cloud membership at NGO connection approval. Host migration and game-state reconstruction are not implemented. Keep the GreedyVox disconnect-exit migration from Stage 10 applied before reconnect testing.

## Boundaries and qualification

This is a single Relay-connected gameplay session (not simultaneous parties/matches), anonymous client authentication, metadata and queue matchmaking foundation. OAuth, account linking, server-service authentication, dedicated server allocation, multiple simultaneous sessions, custom Relay protocol selection, host migration, matchmaking backfill and persistent membership storage remain outside this stage. All cloud joins must actually connect NGO; metadata-only or third-party sessions are not supported. Direct connections after Relay depend on UnityTransport resetting its protocol; the bridge refuses to start a direct connection if the transport is still configured for Relay. Networked UCC gameplay mutations remain restricted by Stage 10 authority guards. No native vendor package was modified.

Run Setup Sample Game and the normal offline regression suite. Run `StageElevenCloudTests.CloudHost_CreatesUpdatesSpawnsAndLeaves` explicitly after linking a test project. It creates a private live session, updates metadata, spawns a generic NGO object and leaves. Also qualify the following with two standalone clients using different auth profiles:

1. Create and join by code, ID and discovery; verify distinct UGS IDs, valid native NGO client IDs, and matching prefabs.
2. Check private/locked/password rules, indexed discovery, metadata changes, capacity, quick join and configured queue matchmaking.
3. Cancel and time out requests before and during SDK completion; verify eventual cleanup and that another connection cannot begin prematurely. Test queue cancellation and forced disconnect/reconnect.
4. Leave, delete and kick; verify cloud membership, native NGO shutdown, no orphan Relay allocations, and old object handles invalidated. Test direct connection after Relay where supported.
5. Verify UCC/NGO integration, vendor migration, and IL2CPP builds separately. This archive was not compiled or run in Unity, and no live service calls were made during preparation.
