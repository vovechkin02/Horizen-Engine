# Stage 17 — Custom Lua behavior nodes and multiplayer AI

## Scope and architecture

This stage builds on Stage 16 and the original Stage 17 plan: native Unity Behavior graph compilation with Lua-defined actions, conditions, decorators, composites and event nodes; per-agent state; dynamically composed graphs; server-authoritative NPC AI with explicitly requested network publication. It preserves the existing Stage 14–16 task catalog and does not introduce Behavior Designer or Photon dependencies.

The implementation is pinned to Unity Behavior 1.0.17. Unity Behavior runs the actual Action, Modifier and Composite nodes; the Lua callbacks run through Horizen's existing main-thread scheduler, not a second behavior-tree interpreter. Native nodes inspect their scheduled results. Network graphs use a private, unspawned local GameObject and disabled BehaviorGraphAgent, with the graph explicitly ticked by the service only under server authority. The actual NPC is bound as `Self`; the local graph host is never exposed as the NPC or added to its NetworkBehaviour layout. The installed package's `BehaviorGraph.Start`, `Restart`, `Tick` and `End` APIs were checked against the 1.0.17 source mirror. See https://github.com/needle-mirror/com.unity.behavior/tree/1.0.17.

## Custom node registration

Use a unique `Lua/` name, optional typed `args` declaration and `timeout` (0.1–60 seconds, default 30), and a required Lua `run(context,args)` function. Each registration belongs to the current resource scope or an explicitly supplied scope. Unregistering or closing that scope cancels active invocations and invalidates compiled nodes that reference it; re-registering the same name does not silently change old compiled templates. `Behavior.getTypes()` and `Behavior.describeTask(name)` expose registered node names and schemas. Register up to 128 custom nodes per VM, with at most 32 arguments per node. The native compiler enforces the existing node/depth/blackboard limits.

| Registration | Node shape | Result |
|---|---|---|
| `Behavior.registerAction(name,config[,scope])` | `{type=name,args={...}}` | `success`, `failure`, `running`, or boolean. `running` schedules the callback again. |
| `Behavior.registerCondition(...)` | Same as action | Boolean; true succeeds. |
| `Behavior.registerModifier(...)` | Add `child={...}` | Boolean guard; true starts the native child, false fails. Child result becomes modifier result. |
| `Behavior.registerComposite(...)` | Add `children={...}` | One-based child index to run, or action result. After a child finishes, the callback receives its index and native status. |
| `Behavior.registerEvent(...)` | Add `event="signalName"` | Waits for a buffered local signal, then executes the action callback with `context.signal`. |
| `Behavior.unregister(name)` | — | Boolean indicating removal. |

```lua
Behavior.registerAction("Lua/Accumulate", {
    args = {amount = "integer"},
    run = function(ctx,args)
        ctx.state.count = (ctx.state.count or 0) + 1
        await(Time.nextFrame())
        ctx:set("score", ctx:get("score") + args.amount)
        return ctx.state.count >= 3 and "success" or "running"
    end
})
Behavior.registerCondition("Lua/Ready", {run = function(ctx)
    return ctx:get("score") >= 3
end})
local definition = {
    blackboard = {score = {type="integer", value=0}},
    root = {type="sequence", children={
        {type="Lua/Accumulate", args={amount=1}},
        {type="Lua/Ready"}
    }}
}
local graph = Behavior.compile(definition)
local agent = Behavior.attach(character,graph)
```

Arguments use native blackboard types and literals or `{var="name"}` references; `target` of type entity defaults to Self. Values are sampled for each invocation. `context.entity` is the live entity handle, `context.server` identifies a network server graph, `context.state` is a Lua table unique to the node's current activation, `context:get(name)` and `context:set(name,value)` access the agent's typed blackboard. Self cannot be overwritten. Composite callbacks additionally see `childCount`, `previousChild` (0 initially), and `previousStatus` (native status string, e.g. `Success`). Event callbacks see `signal` as the string payload. Each activation has independent state; restarting or re-entering a node creates fresh activation state. Persistent agent data belongs on its blackboard. A callback context expires on return, cancellation or timeout; a stored context cannot access the blackboard later. The callback can yield using normal `await` and may spawn scope-owned tasks. On native OnEnd the callback scope is cancelled, rather than calling a separate arbitrary Lua cleanup function. Callback exceptions, timeout and instruction budget failures fail the node, not the game. An event may wait indefinitely before receipt; use an enclosing native timeout when needed. A condition is evaluated once per activation; automatic Behavior Designer conditional aborts are not implemented.

## Dynamic definitions

`Behavior.validate(definition)` compiles and releases a temporary native graph, throwing on invalid definitions. `Behavior.serialize(definition)` validates and produces a versioned Base64 plain-data representation using the existing bounded wire codec. `Behavior.deserialize(text)` returns the plain definition for subsequent validation/compilation. The portable format is limited to 8192 encoded bytes before Base64, depth 8, 512 values, and 128 entries per table. Functions, entity handles, live graph instances, runtime state, cyclic tables and metatables are not serialized. Register the named Lua callbacks before compiling a loaded definition. Addressable Lua modules may return definitions or call registration functions as before; this stage does not import arbitrary authored Unity graph assets. `{type="subgraph",root=...}` compiles an inline native sequence wrapper around a fresh nested definition, sharing the outer blackboard; it is not a separate native asset-backed subgraph or dynamic graph replacement mechanism.

## Multiplayer NPC authority

Use the existing NGO/Unity Multiplayer Services session and authored network character prefab. `Behavior.canAttach(entity)` checks eligibility; `Behavior.attach` automatically selects server mode for a network-bound entity. Server/host must own the session, the root NetworkObject must be spawned and server-owned, the native UCC replication bridge must be ready, and the root must not be a player or have a player input handler. An entity with an existing BehaviorGraphAgent is rejected. No graph is instantiated on observers; clients cannot attach or obtain the server's behavior instance. The existing direct local mutations and network authority checks remain intact. Offline graphs stop during multiplayer. Server graphs and all scheduled node callbacks are cancelled when their scope closes, actor despawns, becomes inactive, or authority/session is lost. Graphs are not transferred to a new owner. A later session requires a new attachment.

```lua
await(Network.registerPrefab("guard","network/prefabs/guard"))
await(Network.startHost({port=7777}))
local guard = Network.Characters.spawn("guard",{position=Vector3.new(0,1,0)})
while not Behavior.canAttach(guard) do await(Time.nextFrame()) end
local agent = Behavior.attach(guard,graph)
assert(agent:getAuthority() == "server")
-- No automatic replication. Publish only the chosen value into an existing
-- server-written variable with the desired read permission.
Network.Variables.create({name="guard.score",type="integer",value=0,readPermission="everyone"})
agent:publish("score","guard.score")
```

`agent:publish(blackboardName,networkVariableName)` is an explicit single write through Stage 13's existing validation, visibility and packet limits. The variable must already exist; its declared type must accept the value. Only the server can publish. The game owns the variable lifetime and update frequency; it may remove it through `Network.Variables.remove`. All other graph state, including custom Lua state, is server-local. This does not make existing vendor messages private or secure. `agent:signal` remains local; use typed Stage 13 RPC/messages for game-defined remote requests, validate them in trusted server code, and never expose arbitrary behavior assignment to clients.

Stage 16 movement/perception and Deathmatch adapters now use the real NPC as the actor, rather than the private graph host. Navigation, movement and facing use the Stage 12 authored native UCC command paths. Motion and attack cleanup is allowed only while the same actor is still natively server-owned. Server UCC adapters support IsAlive, HasTakenDamage, attribute/item/ability/effect reads, self damage/heal, authored ability start/stop, equipment requests, use/reload and local aim target. Other UCC mutation tasks fail in server mode (state, interaction, effects, arbitrary native events and item-set ability helpers). Arbitrary generic component mutations are not enabled on network NPCs. Native combat requests, target visibility, physical hit validation, replication, animation and late-join reconciliation still depend on the existing UCC/GreedyVox integration; do not treat Stage 17 as anti-cheat or vendor RPC hardening. Local signal, cover and formation logic remains server-side. Explicit game-provided candidate sets are still required.

## Verification and qualification

Re-run Horizen > Setup Sample Game. The default sample remains offline and tests a yielding custom action. `StageSeventeenRuntimeTests` checks registration validation, nested definitions, serialization and scope closure; `StageSeventeenBehaviorTests` includes an offline native graph test (composite, modifier, action, condition, signal, independent state and cancellation) and an explicit local host test with the Stage 12 NPC fixture. For two independent players, register identical Addressable content and use `local q=await(Modules.load("network_stage17_qualification"))`, then `q.host("network/prefabs/stage12-character",18787)` on host and `q.client("network/prefabs/stage12-character",18787)` on the second after the host-ready log. Run qualification after main returns in a game-owned task, or raise startup timeout to at least 150 seconds. It checks client attachment denial, private graph access, explicit publication and despawn cleanup. Run actual NavMesh/weapon and two-peer native character tests separately; verify dedicated server and Relay, ownership changes, disconnect/reconnect, callback cancellation/timeouts, native serialization and IL2CPP stripping.

Stage 15 and Stage 16 coverage differences remain as documented in their audits. Stage 17 does not implement full native graph asset serialization, all legacy conditional-abort semantics, automatic blackboard replication, host migration, remote-owned NPC authority, full vendor native synchronization or complete task parity. Unity and a C# compiler were unavailable in the delivery environment. Only structural, Lua syntax, metadata and archive validation are claimed. No vendor package, project manifest or asset outside Assets/Horizen is modified.
