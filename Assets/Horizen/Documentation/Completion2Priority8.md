# Completion pass 2 — Priority 8: Reconstructible world persistence

Engine version 0.19.18. Baseline: supplied 0.19.17 Priority 7 archive. All changes are within `Assets/Horizen`. The legacy `WorldState` schema-1 transform checkpoint, standalone character recipes, item recipes, behavior checkpoints and network recipe APIs retain their previous contracts. `WorldArchive` is a new, separate schema and store; it is not a reinterpretation of an existing `WorldState` record.

## Offline world archives

`WorldArchive.capture({entities = {stableId = entityHandle, ...}, data = portableData})` takes a detached schema-1 archive of an explicit roster, with up to 128 owned registered entities in the active scene. Keys use the existing save record-name grammar. Each direct parent must be in the roster; duplicate entities, missing parents and cycles are rejected. The stable IDs are archive-local; Unity instance IDs, native pointers and Lua handles are never saved. Character IDs exposed by `Character.find` are not automatically reused when reconstructing into a live world.

```lua
local owner = Resources.createScope("original")
local parent = Entity.create({name="Warehouse"}, owner)
local crate = Entity.create({name="Crate",parent=parent}, owner)
crate:setLocalPosition(Vector3.new(1,2,3))
local snapshot = WorldArchive.capture({entities={warehouse=parent,crate=crate},data={round=4}})
assert(WorldArchive.validate(snapshot))
local restored = await(WorldArchive.restore(snapshot))
assert(restored.entities.crate:getParent() == restored.entities.warehouse)
assert(restored.data.round == 4)
restored:close()
Resources.close(owner)
```

The service captures local transforms, name, layer and activation, and infers the source from the actual registered object: generated entity, Addressable instance, or a registered character with a portable generated/prefab recipe. Ordinary generated roots may contain only supported native components. Authored prefab components and untracked authored child transforms are reconstructed from the referenced prefab, not serialized as arbitrary component state. A registered prefab child must have its own owned construction source; borrowed scene roots or borrowed prefab children cannot be captured as owned entities. Native character roots must be active, initialized, alive and idle. Parenting archive entities underneath UCC roots is deliberately unsupported.

| API | Contract |
|---|---|
| `WorldArchive.registerComponent(name,definition)` | Register a trusted Lua component table in the current VM, up to 128 definitions. |
| `WorldArchive.capture(spec)` | Snapshot a live, owned stable-ID roster and optional portable game data. |
| `WorldArchive.validate(snapshot)` | Validate detached envelope, hierarchy, construction source, supported fields and bounded payloads. Native assets, modules and live compatibility are checked during restoration. |
| `WorldArchive.restore(snapshot[,scope])` | Return an operation yielding a new world handle. |
| `WorldArchive.save(slot,spec)` | Capture and atomically write an archive to the game-isolated `world-archives` category. |
| `WorldArchive.read(slot[,backup])` | Read a normal record envelope containing archive data, or nil when missing. |
| `WorldArchive.load(slot[,scope[,backup]])` | Read and reconstruct; return nil for a missing record or an operation for a present record. |
| `WorldArchive.list()` / `delete(slot)` / `restoreBackup(slot)` | List, delete or recover the previous archive generation. |
| `world.entities` / `world.components` / `world.data` | Stable entity handles, component handles keyed by entity and registered module, and detached game data. |
| `world:close()` | Release the candidate world's resource scope and its owned entities. Does not unload a successfully opened managed scene. |

Restore builds a **new candidate world**; it never implicitly destroys the original roster. The game chooses when to close or replace its previous world. Validation precedes native construction. Construction follows a deterministic topological order, waits for native character and inventory readiness, then restores parent relationships, transforms and activation, physics, Lua components, graph blackboards and finally running graph roots. Failure/cancellation releases the candidate scope and pending assets/operations. Native character creation announcements are deferred until commit. Native `Awake`, `OnEnable`, inventory events, authored scene lifecycle callbacks and entity discovery can still observe candidates; external side effects are not globally transactional. Do not initiate unrelated scene changes or networking during restore. The operation has a 120-second timeout. A successful world scope is linked to its managed scene lifetime. A caller-supplied scope must be suitable for the target scene.

The archive records the active scene identity and the managed Addressable scene address where available. A restore can load or activate that managed scene automatically, then verifies its identity. A failed restore attempts to return to the previous active scene and drains a newly loaded scene via existing native scene cleanup. Existing managed scenes are not unloaded on rollback. Non-Addressable scenes must be loaded and active explicitly. Successfully opened scenes are left loaded so the game can use ordinary `Scenes` lifecycle APIs. Multiple active-scene rosters and arbitrary isolated physics scenes are not supported.

## Lua component state

A component's executable definition is not serialized. Register the exact table that was supplied to `Entity.attachScript` (or returned by `require`) and register the corresponding trusted definition in each new VM before loading. Up to 32 unique module names per entity are supported; the stable component identity is entity ID + module name. The archive stores config, enabled state and plain fields of `self` other than `entity`/`config`. Reconstructed components receive a fresh entity handle. Existing lifecycle callbacks run from a fresh instance; they must respect restored fields rather than blindly resetting them. Store stable entity keys in component state and resolve them from the returned world mapping. Suspended coroutines, closure upvalues, subscriptions and native component handles are not persisted.

```lua
local crateComponent = {}
WorldArchive.registerComponent("game.crate", crateComponent)
local crate = Entity.create({})
local token = Entity.attachScript(crate,"game.crate",crateComponent,{label="Stock"})
Component.getScriptState(token).quantity = 8
local record = WorldArchive.capture({entities={crate=crate}})
local world = await(WorldArchive.restore(record))
assert(Component.getScriptState(world.components.crate["game.crate"]).quantity == 8)
world:close()
```

## Native physics and inventory

Ordinary entity body snapshots support one root Rigidbody or Rigidbody2D. Native mass, damping, gravity, constraints, kinematic/body type, collision/simulation flags, velocities and sleep state are captured and restored. Generated entities support up to 16 box, sphere, capsule, 2D box or 2D circle colliders with basic geometry, trigger and enabled state. Generated collider materials, arbitrary mesh/polygon/edge shapes, articulation and joint state require game-defined reconstruction. Authored prefab collider configuration comes from its prefab. Untracked descendant bodies, mixed dimensions and nested directly related bodies are rejected. Simulation is disabled while applying ordinary body configuration; momentum is restored after final placement. This is not a deterministic physics solver snapshot (contacts, accumulated forces, interpolation histories and other solver state are not saved).

Character archives use the existing native character recipes, and supported generated item recipes including native magazine counts, module configuration and item-local idle attributes. Reserve stacks are restored to exact quantities; unexpected stack-only quantities are cleared, and unexpected authored equipment is rejected. Inventory archive capture accepts selected idle equipped generated items, additionally records each category's active item set by stable native definition IDs and state name, and validates the final equipped slot roster. Reconstruction selects matching native item sets and uses immediate native equip/unequip operations. It fails if they do not converge synchronously or if equip changes saved magazine, item state or reserve quantities. All prior item transfer and individual `captureItemState`/`restoreItemState` calls retain their unequipped requirements. Runtime item-set rules, active item abilities, reloads, unknown action modules, automatic item-attribute updates and arbitrary authored items remain unsupported. Character native attribute values and bounds are checked; dead characters, ragdoll poses, active abilities/effects and native attribute timer phase are not serialized. Player device pairing and possession require game orchestration.

## Behavior state and stable references

Compiled portable Lua graphs retain a detached source definition. A world archive automatically captures attached managed compiled graphs, their portable blackboards (including stable entity and transform references and lists), graph identity and whether the graph was running. Restoration compiles a fresh native graph, attaches it stopped, restores the blackboard only after every stable entity is reconstructed, and starts previously running graphs at their root. Native authored graphs, dynamic native subgraphs, unregistered external references and unsupported blackboard types are rejected by the archive adapter. Games must register identical named subgraphs and custom Lua behavior definitions before restoration. Terminal native node state, task-local execution state and running coroutines are not resumed. The previous explicit `agent:checkpoint` API is unchanged.

## Server-private recipe world recovery

`Network.Recipes.captureWorld({characters={stableId=carrier,...},data=...})` captures up to sixteen idle, unpossessed recipe simulations in a ready authoritative server session. Each row contains the existing private portable blueprint, optional synchronized map name and supported managed compiled graph checkpoint. Stable AI references are mapped to the actual native simulations, not the visual carriers. Explicit game data may contain match metadata captured with `Deathmatch.checkpoint`. No peer IDs, admission tickets, authentication credentials, possession reservations or NGO object identities are persisted. Do not send this snapshot to observers: it contains private inventory and attributes.

```lua
-- server, after admission/possession and item abilities have been stopped
local data = Network.Recipes.captureWorld({characters={red=redCarrier,blue=blueCarrier},data={round=4}})
Save.write("server-world",data,1)
-- in a ready server session with the required carrier prefabs and maps registered/loaded:
local world = await(Network.Recipes.restoreWorld(Save.read("server-world").data))
local red = world.characters.red
local redSimulation = world.simulations.red
```

Restore validates every blueprint, required carrier prefab, synchronized map and capacity before spawning. It allocates new carrier identities, builds stable references and restores AI only after every simulation is available. Failed batches attempt to despawn all candidate carriers and close their simulation scopes; prior simulations remain unchanged. The server batch has a 120-second timeout. Per-character native spawn announcements and observer replication can occur before the entire batch succeeds; this is scoped rollback, not an atomic network visibility transaction. It is an explicit server-recovery mechanism, **not automatic host migration**, and it does not restore authored network objects, native pooled projectiles, live possession, RPCs, room membership or peer authentication. Server world capture retains the existing network recipe restrictions (unequipped items and no attached Lua components). The game rebuilds match configuration, joins the new native simulations and restores the existing `Deathmatch` checkpoint, if desired. Fixed an existing checkpoint validation defect where an empty winner string for an unfinished match was incorrectly rejected.

## Save migrations

`Save.migrate(record,targetSchema,steps)` returns a detached migrated record, using explicit synchronous Lua callbacks keyed by the source schema. It validates all required steps first, permits only forward chains of at most 32 consecutive versions, uses the existing VM instruction-budget callback invocation, rejects recursive migrations and nonportable results, and does not modify the input record, disk or backup. Callbacks are trusted game code; side effects outside their data argument are not transactional. They must not yield. The game explicitly saves after validating the migrated data. The record envelope schema and the internal world-archive schema are separate: migrate game data, and use the corresponding archive validator before reconstruction.

```lua
local record = Save.read("progress")
if record then
    local migrated = Save.migrate(record, 3, {
        [1]=function(data) data.points=data.score;data.score=nil;return data end,
        [2]=function(data) data.rank="rookie";return data end
    })
    Save.write("progress",migrated.data,migrated.schema)
end
```

The same existing codec limits apply to all archives and migrated records (1 MiB encoded data, bounded nesting, strings and entries). Atomic disk replacement, checksum validation, backup recovery and game isolation use the existing persistence implementation. Global archive mutations and migrations require unrestricted lifecycle authority and reject shutdown allocation. Existing `Save.write` can still persist already captured portable data during orderly shutdown.

## Qualification and remaining gaps

Six additional tests (three EditMode, three PlayMode) cover cross-VM hierarchy/body/component round trips, invalid hierarchy and failed asset cleanup, migration chains and backup preservation, native character/blackboard restoration, generated loadout restoration, and explicit server roster recovery. Run the full Unity test suites with the repository's actual packages; run `Horizen > Setup Sample Game` and rebuild Addressables for native inventory and network fixtures. Separately qualify managed scene loading/failure/cancellation and equipped-set immediate restoration in native Play Mode. This archive was statically inspected and packaged without Unity compilation, native Test Runner or standalone qualification. The implementation remains partial relative to arbitrary whole-world serialization: multi-scene manifests, arbitrary native components and asset mutations, complete authored inventory, physics joints and solver state, suspended AI/Lua state, host migration, distributed/cloud saves and persistent external sessions remain outstanding. No vendor or project settings have been modified.
