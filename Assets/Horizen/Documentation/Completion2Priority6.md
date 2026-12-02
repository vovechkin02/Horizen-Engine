# Completion pass 2 — Priority 6: Native AI and Behavior parity

Engine 0.19.16 extends the 0.19.15 server recipe architecture and the native Unity Behavior compiler. The archive changes only Assets/Horizen. Existing task paths and prior checkpoint schema 1 remain available. No vendor package or project manifest is edited.

## Recipe NPC authority and possession

Use the server-only native simulation handle returned by `Network.Recipes.getSimulation(carrier)`, not the replicated visual carrier. `Behavior.canAttach`, `Behavior.attach`, native UCC and tactical commands use the live carrier to verify the server-owned simulation. The simulation must be published, ready, local and controlled by the live server; the carrier must still be spawned, server-owned and registered. Ordinary local entities cannot attach behavior during a network session. Authored network characters continue to use the original native authority path.

```lua
local actor = Network.Recipes.getSimulation(carrier)
assert(Behavior.canAttach(actor))
local graph = Behavior.compile({root={type='waitFrames',frames=30}})
local agent = Behavior.attach(actor,graph)
assert(agent:getAuthority()=='server')
```

`Network.Control.assign` terminates the existing Horizen graph before adding possession, while it still has cleanup authority. If item abilities remain active after cleanup, the grant is rejected. A failed grant does not reattach the old AI graph. Possession, death, authority loss, despawn and scene synchronization invalidate server graph execution; the game may attach a fresh graph when `Behavior.canAttach` permits it. Native command cleanup is separated from execution permission during a scene transition, but must never write to a possessed or quarantined actor. The server still owns native simulation; no new client RPC is introduced. External vendor authorization and client visual reconstruction remain outstanding. Tactical loot resolves the actual carrier before executing the existing native collection path. Canonical loot restrictions are unchanged.

Match roster admission uses the same authoritative native actor resolver, but does not exclude logically possessed actors: they remain valid match participants. Restricted AI/RPC invocations cannot administer matches or mutate other agents through cached instance handles. Custom nodes should use their own `ctx:get` and `ctx:set` methods for blackboard writes; native cross-tree commands remain explicitly deferred and authority checked.

## Composable conditional aborts

The `reactiveSelector` retains `none`, `self`, `lowerPriority`, and `both` modes and the old Boolean literal/linked-variable schema. Each guard can now be a pure nested expression:

- Boolean literal or `{var='name'}` (Boolean blackboard variable).
- `{all={expression1,expression2}}`, `{any={expression1,expression2}}`, or `{['not']=expression}`.
- `{variable='name',operator='ge',value=3}` with `eq`, `ne`, `gt`, `ge`, `lt`, `le`; the right operand may also be a compatible `{var='other'}`. Equality supports Boolean, string and numeric scalars; ordering is numeric only.

```lua
local definition={
    blackboard={ready={type='boolean',value=false},
        ammunition={type='integer',value=0},blocked={type='boolean',value=false}},
    root={type='reactiveSelector',abort='both',guards={
        {all={{var='ready'},{variable='ammunition',operator='gt',value=0},
            {['not']={var='blocked'}}}},true},children={
        {type='waitFrames',id='engage',frames=2},
        {type='waitFrames',id='patrol',frames=1000}}}
}
local graph=Behavior.compile(definition)
```

Expressions compile into bounded, serialized postfix instructions referencing native linked operands. Instructions are parsed at node start, not during every reevaluation. No speculative actions or Lua evaluation occurs in the guard. Limits: depth 8, 16 children per all/any group, 256 operands per selector; graph limits remain 256 native nodes and depth 24. Lower-priority transitions are edge-triggered, self-abort requires the active guard to become false, and selection resumes according to the mode. Guard reevaluation occurs during native composite updates, not as an independent global observer. Native scheduling order, nested legacy abort semantics and arbitrary Behavior Designer condition tasks are not guaranteed identical.

## Selectable Lua-generated subgraphs

`switchSubgraph` is a native composite selecting one of 1–16 precompiled child trees using a one-based integer or linked integer operand. While running, a changed selection ends the old active child and starts the selected child. Invalid indices fail; after the composite terminates the game must restart the graph (or use a repeating enclosing graph) to evaluate a new selection. Child trees can use registered named subgraphs, inline definitions, or nested selectors.

```lua
local graph=Behavior.compile({
    blackboard={selection={type='integer',value=1}},
    root={type='switchSubgraph',selection={var='selection'},children={
        {type='waitFrames',frames=300},
        {type='success'}
    }}
})
local agent=Behavior.attach(actor,graph)
agent:set('selection',2)
```

This supports dynamic selection with shared native blackboard links and server-compatible compiled children. It is not arbitrary graph hot replacement: topology remains fixed until compilation. The previous `nativeSubgraph`/`setSubgraph` Addressable graph path remains offline-only. Trusted authored graphs and native event channels remain offline-only because arbitrary authored native nodes may bypass the authority boundary. No vendor behavior scheduler is replaced.

## Stable-reference behavior checkpoints

`agent:checkpoint()` continues to capture schema 1 portable scalar values. `agent:checkpoint(references)` captures schema 2, adding native entity, transform, entityList and transformList values encoded as game-defined stable keys. A reference map is a plain table of unique string keys (up to 96 characters) to distinct live entity handles; maximum 256 bindings. Lists have at most 128 entries. Missing stable mappings fail capture/restore rather than inventing IDs. Null single references are allowed; destroyed single references become null. Unavailable list elements are rejected. Generic object/component references are not captured. The graph identity still requires a serializable original graph definition, so declare entity variables without live-handle defaults and set them after attachment.

```lua
agent:set('target',objective)
local state=agent:checkpoint({objective=objective})
Save.write('npc-ai',state)
agent:stop()
assert(agent:restoreCheckpoint(state,false,{objective=recreatedObjective}))
```

Pass the reference map as the third restore argument, after the restart flag. Restore validates graph identity, schema, complete supported blackboard fields, types and mappings before mutating variables. Optional restart starts at the graph root, not the suspended native execution position. Existing schema 1 data can be restored without references. Custom Lua registration code must be recreated consistently by the game; suspended coroutine state, random streams, native instruction pointers and transient task state are not persisted across VMs.

## Match publication and persistence

Create a server-written, everyone-readable table network variable, then bind the configured server match to it:

```lua
Network.Variables.create({name='scoreboard',type='table',value={}})
Deathmatch.bindScoreboard('scoreboard')
```

`Deathmatch.getPublicStatus()` returns state, winner, integer remaining seconds and team scores, without live handles or private weapon data. The publisher checks for changes at most four times per second, uses existing permission-filtered Network.Variables synchronization, and is included in its late-join snapshot. The existing 2048-byte variable packet limit still applies. Oversized state, removed variables or network errors disable publication with a warning. Pass nil to unbind. Closing/resetting the match removes the binding but does not remove the game-owned variable or overwrite its last value; the game may reset it explicitly.

```lua
local refs={red=redActor,blue=blueActor}
local state=Deathmatch.checkpoint(refs)
Save.write('match-state',state)
Deathmatch.close()
Deathmatch.configure({duration=60,scoreLimit=5,respawnDelay=-1})
Deathmatch.join(redActor,'red'); Deathmatch.join(blueActor,'blue')
assert(Deathmatch.restoreCheckpoint(state,refs))
```

Match checkpoints contain configuration, state, remaining timer, team scores, winner, stable roster keys, member kills/deaths and remaining respawn delays. Restore requires a freshly configured roster with the same teams and native health/life state. All data is validated before applying scores or timers. The game must reconstruct the native characters, health, spawn markers and resources first. Queues, noise, memories and cover reservations are transient; they are not restored. This is match metadata restoration, not world reconstruction or host migration.

## Tactical behavior improvements

`Movement/HoldGeometryCover` accepts `threat`, `radius`, `spacing`, `mask`, `speed`, `arrival`, `duration`. It reserves reachable occluded cover using the existing bounded native NavMesh search, rechecks exposure at most twice per second, repaths when the selected point is exposed, and releases the reservation when stopped, failed or completed. Duration is bounded at 600 seconds. This requires a native NavMeshAgent and the appropriate UCC movement ability. It does not automatically select a stance or author a crouch ability. Queue and VFormation now use separate reservation groups and reject non-teammate leaders for registered match members. Generic target discovery excludes visual recipe carriers. Existing grenade trajectory checks remain conservative estimates; exact projectile/fuse simulation, full combat state machines and complete steering parity remain outstanding.

## Verification

New EditMode test `CompletionTwoPrioritySixTests` validates nested guard and switch schemas, cycle rejection and the new tactical task. PlayMode `CompletionTwoPrioritySixBehaviorTests` covers abort/switch execution, stable reference remapping, failed restore without partial mutation and an explicit host recipe NPC/match/scoreboard qualification scenario. Run Setup Sample Game and rebuild Addressables for the recipe carrier fixture, then execute the tests alongside the earlier Behavior, tactical and networking suites. Test possession while an AI action is running, disconnect, scene transition, death and late join from a second process. Source structure, Lua syntax and archive integrity are checked in packaging; native compilation, runtime tests, IL2CPP and multi-peer qualification were not available in the delivery environment. Mapping coverage is not exact behavioral parity.
