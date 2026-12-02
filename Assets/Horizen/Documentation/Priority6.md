# Priority 6 — Native graph infrastructure and multiplayer AI

## Scope

This pass extends the Stage 14/17 native Unity Behavior 1.0.17 integration from 0.19.5. All delivered files are inside Assets/Horizen. The Unity package remains unmodified. The existing Lua-compiled graphs, custom Lua nodes, Stage 16 tactical tasks and previously registered mappings remain available.

## Authored native graphs

`await(Behavior.loadGraph(address[, scope]))` loads a trusted Addressable **runtime BehaviorGraph**, not an authoring graph editor asset, and returns an opaque template. `Behavior.getGraphInfo(template)` describes its root blackboard, source kind, offline-only restriction and optional checkpoint identity. Use the existing `Behavior.attach(entity, template[, options[, scope]])` and `Behavior.release(template)` APIs. Root `Self` must be a non-shared GameObject variable; root variable overrides use the existing supported Lua types. Node inspection uses module index and native node GUID for authored graphs. Shared native variables remain controlled by the authored graph; the Lua handle cannot directly overwrite them.

Native graphs may contain code that bypasses Horizen's authority guards, so authored graph attachment and native subgraph slots are offline-only. Native graph assets are retained in the existing bounded VM-owned world asset cache; releasing a public template does not invalidate attached clones or native pooled subgraphs. A VM restart releases the retained assets. Authored graphs must be trusted and compatible with the installed package; dynamic subgraphs inside arbitrary authored assets are not independently security-audited.

## Dynamic native subgraphs

```lua
local source = await(Behavior.loadGraph("behavior/priority6-fast", scope))
local graph = Behavior.compile({
    blackboard = {score = {type = "integer", value = 0}},
    root = {type = "nativeSubgraph", id = "current", bindings = {score = "score"}}
}, scope)
local agent = Behavior.attach(actor, graph, {start = false}, scope)
await(agent:setSubgraph("current", source))
agent:start()
```

A slot is a real native `RunSubgraphDynamic` node. `bindings` maps child root variable names to parent blackboard names (up to 32; exact types, non-shared, excluding Self). Assignment is deferred outside traversal; source changes while running invoke Unity Behavior's native subgraph replacement mechanism. Setting the same source does not force a restart. Unassigned slots fail. Assign only preloaded authored asset handles. Named and inline Lua subgraphs still compile as part of the caller graph. Native dynamic subgraph execution is not an arbitrary Lua graph hot-reload mechanism; cross-asset recursive authoring is the author's responsibility.

## Conditional aborts

```lua
{ type = "reactiveSelector", abort = "both",
  guards = {{var = "urgent"}, true},
  children = {urgentBranch, normalBranch} }
```

The native composite evaluates a boolean operand for each ordered child. `none` tests guards only when selecting a branch. `self` aborts an active branch whose guard becomes false. `lowerPriority` preempts a running lower-priority branch when a higher-priority guard becomes true. `both` enables both. A failed higher-priority action is not speculatively restarted each frame. Existing SelectorEvaluator and ConditionalEvaluator remain unchanged. This explicit reactive-selector model does not reproduce Behavior Designer's entire nested conditional-abort manager or observer graph.

## Native event channels

`await(Behavior.loadChannel(address[, scope]))` loads a native EventChannelBase asset. Supports the package's zero-argument channel and generic channels of up to four supported portable primitive/vector/color/rect/quaternion values; no arbitrary object references or custom dispatch classes. `channel:getTypes()` exposes the native signature. `channel:send({ ... })` enqueues a validated native event for the next engine poll (maximum 128 pending messages). `channel:bind(entity, signalName)` creates a native event listener and forwards messages to that agent's bounded signal inbox. The payload is `Data.encode`-compatible positional Lua data; existing Lua event nodes may decode `ctx.signal` using `Data.decode`. `subscription:release()` removes its listener; `channel:release()` releases the handle and subscriptions. `channel:getDropped()` counts inbox/encoding failures. No Lua coroutine runs in the native event callback; only bounded data conversion and buffering occur. Channels are local/offline, not automatically replicated; the network RPC/message layer remains the explicit transport for multiplayer messages.

## State persistence

`agent:checkpoint()` returns plain versioned data with the graph definition identity, informational status and typed portable blackboard variables. Save it with `Save.write` or `Data.encode`. `agent:restoreCheckpoint(checkpoint[, restart])` requires a non-running compatible Lua graph, validates the complete schema and then applies values with rollback on setter failure; optional restart begins at the root. The graph identity hashes canonical Lua data and the current registered subgraph definitions. Entity/component references, native subgraph slots, arbitrary authored assets and live callback functions are not portable; graphs with nonserializable definitions cannot create portable checkpoints. Game code must restore entity references separately and version its Lua callback semantics. Native side effects and the running node stack are not captured by a portable checkpoint.

`agent:captureNativeState()` uses Unity Behavior's `JsonBehaviorSerializer` and an in-memory object resolver on trusted authored offline graphs with built-in nodes and without dynamic subgraph nodes. `agent:restoreNativeState(token)` requires the original stopped agent and its latest opaque token. The token is single-use, same-VM, limited to 1 MiB per snapshot and 16 live agents with snapshots. Referenced objects must remain live. This invokes native runtime-state deserialization, not a replay or a Lua interpretation of node statuses. Raw JSON is never accepted from Lua, a save file or a network packet. Failed native restoration disposes the agent rather than keeping a partially deserialized graph. Exact timing and native node support depend on the package serializer and require Unity qualification. Cross-VM native-state restoration and live coroutine/native custom-node continuation remain outstanding.

## Server AI lifecycle

Horizen now explicitly ticks offline and server-owned graphs after checking entity/authority state; the native agent remains disabled to avoid double ticks. Offline agents are disposed when a network session begins. Server-owned NPC graphs support the existing deferred StartBehaviorTree, StopBehaviorTree, RestartBehaviorTree and PerformInterruption tasks between authorized agents in the same server role scope. Waiting for another graph is capped at 60 seconds, and synchronized blackboard transfers are limited to matching portable types. Revoked/despawned or player-assigned NPCs lose graph authority. Existing explicit `agent:publish` remains the supported way to replicate selected blackboard variables; no automatic publication of private AI state. Remote-owned NPC graph execution, native authored graph security qualification, native UCC replication parity and host migration remain outstanding.

## Qualification

Run **Horizen > Setup Sample Game** again and rebuild Addressables. The setup creates native Slow/Fast BehaviorGraph assets and a native text channel in Assets/Horizen/Samples/Behavior, registering `behavior/priority6-slow`, `behavior/priority6-fast` and `behavior/priority6-channel`.

- `PrioritySixRuntimeTests`: compiler schemas, graph identity and invalid bindings.
- `PrioritySixBehaviorTests`: reactive branch preemption and checkpoint restoration; explicit tests for native asset replacement, event delivery, native snapshot restore, same-server cross-tree authority and offline-only enforcement.
- Existing full EditMode/PlayMode suites should be rerun; particularly prior graph lifecycle, NPC and tactical qualification tests. Native authored asset serialization, event registration, shared variable behavior, native-state restoration and IL2CPP require real Unity execution. The sample adds a portable checkpoint and reactive graph demonstration.

This is a source implementation pass. No Unity Editor, package compiler or Unity Test Runner was available in the packaging environment. The native integration and runtime behavior are not claimed verified. No external packages or project manifests have been modified.
