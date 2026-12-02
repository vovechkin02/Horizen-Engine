# Stage 13 — Lua RPC, network variables, messages and role lifecycle

## Design

Stage 13 extends the existing NGO session service. It does not replace the native UCC/GreedyVox replication from Stage 12. It uses one versioned NGO named-message channel (`horizen.lua.v1`) with reliable fragmented sequenced delivery and a bounded binary plain-data format. The server uses NGO's authenticated-to-the-connection sender ID, not a sender supplied in the payload. This is a transport identity, not a verified Unity Gaming Services account identity. No new packages, runtime-generated NetworkBehaviours, Lua bytecode transfer, unrestricted CLR deserialization or Photon dependency are introduced. The repository resolves NGO 2.14.0; the API was checked against the existing integration and the public NGO API documentation. Unity compilation and actual multi-peer execution are not verified here.

## Connection readiness and role lifecycle

The Stage 10 direct and Stage 11 Relay-backed start operations remain unchanged. After native startup the script transport registers its handler. A client retries a small hello packet until the server responds with its visible initial variable values and a ready marker. `Network.isReady()` reports script-protocol readiness; `await(Network.awaitReady([timeoutSeconds]))` waits for it (default 15 seconds). `Network.getStatus().scriptReady` reports the same state. Server and host are ready immediately after their native start operation succeeds; `Network.getReadyClients()` (server only) returns peers that have completed the script handshake. Native connected clients and script-ready clients are distinct. The transport uses the same manager and session for both direct and Relay connections.

The entry module may define:

| Callback | Arguments | Timing |
| --- | --- | --- |
| `onServerStarted` / `onClientStarted` | `{role,host,localClientId}` | Deferred after NGO role startup, before role main is scheduled. |
| `serverMain` / `clientMain` | Same context | Optional yieldable role entry functions; once per role per session. |
| `onClientConnected` / `onClientDisconnected` | NGO client ID string | Deferred native connection notifications; initial connected peers are enumerated on start. |
| `onNetworkTick` | `{tick,time,server,client}` | Once per observed change in NGO server tick, sampled in engine Update; not every native tick. |
| `onSessionJoined` / `onSessionLeft` | Room snapshot / session ID | Cloud session membership callbacks. |
| `onServerStopped` / `onClientStopped` | Role context | Deferred after role scopes are closed. Client stop precedes server stop for a host. |

Common `main(context)` runs once per VM. Single-player runs neither role; host runs both, dedicated server only server, remote client only client. Role callbacks run even during asynchronous main startup; ordinary frame callbacks still wait for main. Only the role main functions can yield; lifecycle callbacks can use `Task.start`. Use `await(Network.awaitReady())` in clientMain before calling RPCs. Role functions must **not** start a role again: the common main or UI initiates connection. Separate Lua modules can be loaded with `await(Modules.load("server"))` / `require` as usual and invoked from the role mains. There is no second VM, duplicated common initialization or hardcoded game type. On session shutdown, role tasks/subscriptions and scoped endpoint registrations are released; stop callbacks execute in the game scope, outside the closed session. If a session starts and stops before a role start callback can be delivered, that callback pair is skipped. The existing global lifecycle events remain available. `network.ready` notifies clients of handshake success; `network.peerReady` notifies the server of remote handshake success.

```lua
local Game = {}
function Game.main(context)
    -- Register common endpoints before connecting. The UI can instead start the session later.
    Network.RPC.register("getScore", {
        direction = "server", result = "integer",
        handler = function() return Network.Variables.get("score") end
    })
    await(Network.startHost({port = 7777}))
end
function Game.serverMain(context)
    Network.Variables.create({name = "score", type = "integer", value = 0})
end
function Game.clientMain(context)
    await(Network.awaitReady())
    Log.info(await(Network.RPC.callServer("getScore", {})))
end
function Game.onServerStopped(context)
    Log.info("Server stopped")
end
return Game
```

For clients joining an existing game, register the same schema before connecting. To avoid racing role initialization, register common RPC definitions in common main and initialize required variables before accepting game-level requests. The handshake proves protocol version compatibility, not that game schemas or game content are identical; incompatible schemas reject calls or time out.

## RPC API

`Network.RPC.register(name, {direction, parameters?, result?, permission?, ownerParameter?, handler?})` registers a named schema. A send-only declaration can omit handler; the receiver must have a handler. Register the same name, direction, fields and return type on both participating peers. Names are case-sensitive identifiers up to 96 characters (letters, digits, underscore, period and hyphen; first character letter or underscore). There is no arbitrary remote method invocation. `Network.RPC.unregister(name)` removes a declaration; registration belongs to the currently running resource scope. Root declarations survive a session and role/task-local declarations do not. `callServer(name, payload[, timeout])` and `callClient(clientId, name, payload[, timeout])` return operation tokens. Await for a single typed return value. Default timeout 10 seconds, range 0.1–60. `callClient` is server-only; a host can loop back through either direction. Clients cannot call other clients directly.

Direction is the receiver (`server` or `client`). Only the server can send a client-direction invocation. For server endpoints, `permission="everyone"` (default) accepts connected script-ready clients, `permission="server"` accepts only server sender (host loopback), and `permission="owner"` requires `ownerParameter` naming a `networkObject` parameter whose current owner is the sender. The server also verifies that declared object references are spawned and visible to the requesting client. Handlers receive `context.sender` (canonical unsigned 64-bit NGO ID string), `context.isServerSender`, `context.direction`, and `context:owns(entity)` (native ownership at the time of the call). Context ownership checks become invalid when the invocation ends. The handler runs in an isolated session-owned scheduler task and can await native operations. The engine does not authorize arbitrary gameplay actions merely because the sender owns an object. Validate role, match phase, distance, resources, rate and other game-specific constraints in trusted server code, and recheck ownership after yielding. Client results are untrusted client data.

```lua
Network.RPC.register("inspectOwnedObject", {
    direction = "server",
    permission = "owner",
    ownerParameter = "object",
    parameters = {object = "networkObject"},
    result = "boolean",
    handler = function(context, data)
        return context:owns(data.object)
    end
})
-- On a connected client with an actual owned network object:
local owned = await(Network.RPC.callServer("inspectOwnedObject", {object = player}))
```

Supported schema types: `boolean`, `number` (finite IEEE double), `integer` (exact signed safe Lua integer), `string` (UTF-8), `table` (plain nested arrays/maps), `vector3`, `quaternion`, and `networkObject` (live Horizen network root handle encoded as its native ID). All parameter fields are required, unknown fields rejected. Return type can additionally be `nil` or `any` (default: plain data, including nil). Nested table fields are structurally validated, but not given application-specific schemas. Entity handles must be declared explicitly as networkObject fields; functions, userdata, cycles and metatables cannot cross the wire. A typed networkObject is resolved on the receiver rather than trusting a Lua table or ID supplied as a handle. Values returned by the client must never be treated as authoritative.

## Messages

`Network.Messages.register(name, {direction, parameters?, permission?, ownerParameter?, handler?})` uses the same validation and permissions as RPC. `unregister(name)`, `sendServer(name, payload)`, `sendClient(clientId, name, payload)` and server-only `broadcast(name, payload)` provide one-way queued delivery. Broadcast returns the count of ready recipients with visibility of declared object references. Messages do not have response or completion guarantees beyond the native transport, and no automatic forwarding occurs. A message handler receives the same context and data. Use RPC when an application-level result is needed.

## Replicated variables

`Network.Variables.create({name,type,value,writePermission?,readPermission?,owner?})` creates a session variable on the server. `writePermission` must be `server` (default). `readPermission` can be `everyone` (default), `server`, or `owner` (requires a connected NGO `owner` ID). The server always has access. Owner permission is a fixed session member ID, not dynamic object ownership; owner-private variables are removed when that client disconnects. Clients automatically discover visible variables from server packets. There is no client-write or client-predicted variable mode. This is a session-level custom replication container, not a new NGO NetworkVariable component per variable. Native character snapshots remain separate.

| API | Result |
| --- | --- |
| `create(options)` | Snapshot `{name,type,value,readPermission,writePermission,owner?}`. |
| `get(name)` / `exists(name)` | Fresh value copy or nil / whether visible declaration exists. |
| `getAll()` | Array of visible snapshots. |
| `set(name,value)` | Server-only validated update; returns current value copy. |
| `remove(name)` | Server-only removal, returns boolean. |
| `onChanged(name,callback)` | Scope-owned event subscription token (use Events.off). |

```lua
Network.Variables.create({name = "score", type = "integer", value = 0})
Network.Variables.set("score", 25)
Network.Variables.onChanged("score", function(event)
    if not event.removed then Log.info(event.value) end
end)
```

`Events.on("network.variableChanged", callback)` observes all local visible changes, including initial replication and removal. Each event includes snapshot fields and `removed`; removal has no value. Events are deferred until ordinary game event dispatch is running. Values are copied on store/get so changing a returned table does not alter state. A typed networkObject variable is sent only to currently visible recipients; `get` returns nil if its object is absent locally. Visibility changes alone do not resend declarations; set the variable again when visibility changes. Use server-only reads for confidential object data. Session shutdown clears all variables without per-variable removal notifications. Late joiners receive the current visible variables before ready. Replication is reliable sequenced but not durable storage: application queue overflow, disconnection or transport failure may lose updates; the current implementation does not implement automatic resynchronization after overload. Use these low-rate game-state variables for score, match state and HUD data, not high-frequency transform/animation simulation.

## Limits, cleanup and security

- Maximum 8192 bytes per packet, 2048 bytes per variable packet and per individual string, 128 entries per table, depth 8, 512 total data nodes, 32 schema fields, 128 RPCs and 128 message declarations, 64 variables, 64 outbound requests and 64 inbound invocations, 8 active invocations per sender. Receiver queue is limited to 256 packets and 1 MiB, with 48 packets processed per update. Server limits each remote sender to 64 packets and 128 KiB per engine real-time second. The limits protect the script channel, not the underlying transport or vendor RPCs. RPC request IDs are monotonically increasing and replayed requests are ignored. Responses are correlated by sender, request ID and endpoint name. The handler runs at most 30 real-time seconds. Remote exceptions and invalid results return generic errors, not stack traces. Instruction budget exhaustion is isolated to the invocation and its inherited child scopes instead of faulting the entire engine; trusted scripts can still misuse explicit external scopes or synchronous native callbacks.
- NGO receive callbacks only copy bounded bytes and enqueue them; Lua execution happens on the main-thread scheduler. Host loopback follows the same queue, schema and response path but does not exercise the physical transport. Stopping or losing the session cancels requests and invocation scopes, clears variable state and unregisters the channel. Closing a registration scope cancels its incoming invocations. A caller timeout/cancel does not undo or cancel a handler already executing remotely. Design idempotent transactional gameplay actions when retrying. No encryption beyond the configured Unity Transport/Relay security is added. Do not send passwords or sensitive credentials through these APIs.
- Stage 12 server-owned character mutation restrictions are unchanged. This is a safe foundation for game-defined requests, not automatic authority transfer, anti-cheat, UGS-to-NGO identity mapping, host migration, connection approval or a full vendor RPC hardening pass. The existing GreedyVox RPCs remain separate and need review before accepting untrusted players. No native Photon dependency removal has been completed outside Assets/Horizen.

## Qualification

Re-run **Horizen > Setup Sample Game** to register `scripts/network_stage13_qualification`. The ordinary sample remains offline. Run `StageThirteenRuntimeTests` (wire codec and offline validation) and `StageThirteenNetworkTests` (host RPC, error/budget isolation, owner references, messages, variables, roles, stop). Existing Stage 10–12 tests should also be run. For actual transport, use two independent local players with identical game content, with `local q=await(Modules.load("network_stage13_qualification"))` and `q.host(18783)` on the first and `q.client(18783)` on the second after the host-ready log. Use a startup timeout of at least 120 seconds or schedule the qualification after main returns. It checks late join, server-only endpoint rejection, variable write denial, owner-private visibility, both RPC directions, one-way message and disconnect cleanup. Test dedicated server, Relay session, malformed/oversized payloads from a separate client, rate limits, reconnection, hidden objects, scoped endpoint removal, simultaneous calls and IL2CPP before release. The included tests and scripts are not claimed to have executed in Unity.

Native API reference: https://docs.unity.cn/Packages/com.unity.netcode.gameobjects%402.13/api/Unity.Netcode.NetworkObject.html (visibility queries). The project uses the installed NGO custom messaging APIs already used by GreedyVox's transform monitor.
