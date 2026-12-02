# Horizen Lua API guide — 0.19.10

This guide is an index into the actual Lua binding surface, not a replacement for the detailed stage specifications. The runtime is Lua-first, with explicit native capabilities, opaque identity handles and a cooperative scheduler. Use American English identifiers as implemented in the source.

## Discover the running API

```lua
local all = Diagnostics.getApiContracts()
local storage = Diagnostics.getApiContracts("Save")
assert(storage.write.arityKnown)
assert(all.globals.await.minArgs == 1)

local owner = Resources.createScope("example")
local entity = Entity.create({name = "Example"}, owner)
local methods = Diagnostics.describeHandle(entity)
assert(methods.getPosition.minArgs == 1)
assert(methods.setPosition.maxArgs == 2)
Resources.close(owner)
```

`getApiContracts([moduleName])` returns a detached startup snapshot. Module keys map to member-path maps (`Network` contains paths such as `Variables.resync`); `globals` describes `await` and `require`. A missing module returns nil. The previous `Diagnostics.getApi()` list-of-names format is unchanged. `describeHandle(table)` inspects current callable fields, including nested handle modules. It does not invoke getters, callbacks or metamethods and does not assert that the handle is alive. Inspection is bounded to depth 3, 512 callable members and 4,096 visited entries per table walk. Unknown, replaced or unregistered callables are labeled `arityKnown = false` rather than inventing signatures.

A callable contract contains `kind` (`native` or `lua`), `arityKnown`, and when known `minArgs`, `maxArgs` and `arityEnforced`. Counts are **raw native argument counts**, including the implicit self receiver in `entity:getPosition()`. Lua helper functions have documented counts; Lua itself can accept or ignore extra arguments. `arityEnforced` means the native callback or its standard forwarded method validates the count. It does not establish permitted values, native availability or return type. Native options are validated independently by their owning services.

```lua
local stats = Diagnostics.getStats()
Log.info("Active operations: " .. stats.activeOperations)
Log.info("Active Lua tasks: " .. stats.activeTasks)
Log.info("Subscriptions: " .. stats.eventSubscriptions)
Log.info("Queued events: " .. stats.queuedEvents)
```

## Module and handle map

| Module / handle family | Purpose | Detailed source documentation |
|---|---|---|
| Engine, Application, Log, await, require | Bootstrap, application lifecycle, logging, asynchronous result and module loading | Stage1.md, Stage2.md, Priority7.md, Priority8.md |
| Resources, Task, Time, Assets, Modules | Scope ownership, tasks, waits, Addressables and Lua module caching | Stage2.md, Priority9.md |
| Entity, Component, Events, Transform, Vector3, Quaternion | Entity identity, components, events, transforms and value helpers | Stage3.md |
| Scenes, GameStates, GameModes | Local scene and game flow | Stage4.md, Priority3.md |
| Character, character handles, Item, inventory and combat handles | UCC assembly, locomotion, abilities, inventory, combat and health | Stage5.md–Stage8.md, Priority1.md, Priority2.md |
| Camera, Input, Physics, Physics2D, Animation, Timeline | Cameras, input contexts, native physics, animation and Playables | Stage9.md, Priority7.md |
| Network and nested modules | NGO lifecycle, MPS rooms, matchmaking, replicated characters, RPCs, variables, scenes, admission, control, loot | Stage10.md–Stage13.md, Priority3.md |
| Behavior, behavior agents, channel handles | Native task compiler, runtime graphs, event channels and Lua nodes | Stage14.md–Stage17.md, Priority4.md, Priority6.md |
| Deathmatch | Authoritative tactical coordination, scores and match resources | Priority5.md |
| UI, Audio, Graphics, Screen, Cursor | UI Toolkit, audio voices, graphics bindings and platform presentation | Stage18.md, Priority8.md |
| Data, Save, Storage, Settings, WorldState, Localization | Portable data and persistence, profiles, checkpoints and text catalogs | Stage19.md, Priority9.md |
| Diagnostics, DebugTools | API discovery, measurements, cooperative Editor checkpoints | Stage19.md, Priority9.md, Priority10.md |

## Behavior descriptor consistency

```lua
local sequence = Behavior.describeTask("Composites/Sequence")
assert(sequence.canonical == "sequence")
assert(sequence.fields.children.required)
local task = Behavior.describeTask("Unity/Math/IntOperator")
assert(task.args.a == "integer")
```

`Behavior.getTypes()` includes core flows, legacy aliases, typed task adapters and currently registered custom Lua nodes. `describeTask(name)` now returns a descriptor for all those families. Typed task adapters still return `args`, optional `output`, `outputs` and `requiresValueType`; native flow descriptors contain `kind = "flow"`, `canonical`, `fields` and an empty `args` map because the flow options live at node top level. Flow field descriptors have `type` and `required`. Operand types accept a literal or a linked `{var="name"}` of the indicated blackboard type. `subgraph` specifies an exclusive `root|name` pair. Native subgraphs are offline-only. Custom node descriptors retain their declared kind and argument map. Missing task names are rejected.

For per-task historical coverage, see Priority4TaskCoverage.md and Stage16TaskCoverage.md. Those reports establish mapping coverage only.

## Ownership conventions

All callbacks and tasks must respect their native owner. A closed scope cancels its operations and destroys/releases owned resources in reverse registration order. `await` must run in an engine-scheduled coroutine, not a synchronous lifecycle or event callback; use `Task.start` when needed. AI and RPC invocation scopes cannot explicitly allocate to an unrelated scope via the common resolver. Deferred operations run in their actual owner scope and do not execute after a guard fails. A native handle's table identity is not its serialized data; persist stable IDs and validated plain data, never live handles or callbacks. Client/server authority is checked by each native service; do not treat the contract index as an authorization check.

## Source inventory and maintenance

`LuaBindingIndex.json` is a deterministic source registration-site inventory. Each row contains `source` (relative to Assets/Horizen), `line`, `kind`, `receiver` (the C# local or helper identifier), `member`, raw `minArgs`/`maxArgs`, and `arityEnforced`. It includes literal `Bind`, `Method`, `Both`, `method`, `RegisterLog` and explicit `ApiContracts.Record` calls; generated names and alias expansion remain runtime-only. Use `Tools/generate_api_index.py --check` after editing source. The inventory is not a compiler or a count of distinct Lua API paths. Use the actual VM metadata and stage documents for a particular native handle, option schema, and execution requirement.

## 0.19.11 lifecycle permission metadata

Global lifecycle bindings additionally report `permission = "globalLifecycle"` and `allowedDuringShutdown`. Restricted AI/RPC invocations cannot call these bindings, including cached aliases. Pending work must belong to the invocation's own scope. See `Completion2Priority1.md` for policy and compatibility details.

## Completion pass 2 character recipes

`Character.makeRecipe`, `makePrefabRecipe`, `validateRecipe`, `createRecipe`, `inspectConfiguration`, `captureConfiguration`, `exportRecipe`, `rebuild` and `convertController` provide the versioned character reconstruction interface. Character ability/effect/movement handles support `addCustom` on their respective collections and `getCustomDefinition` on native handles. See [Completion2Priority2.md](Completion2Priority2.md) for exact schemas, ownership and reconstruction limitations.

### Completion pass 2 — portable items

`inventory:exportDefinitionRecipe`, `importDefinitionRecipe`, `makeItemRecipe`, `validateItemRecipe`, `createItemRecipe`, `exportItemRecipe`, `captureItemState`, `restoreItemState`, and `transferRecipeTo` provide portable offline item reconstruction and supported idle native state transfer. See [Completion2Priority3.md](Completion2Priority3.md) for schemas and limits.

For the expanded `Network.Admission` and `Network.Control` contracts, server-issued identity tickets, logical possession, leased gameplay intents, local HUD and camera, and security boundaries, see [Completion2Priority4.md](Completion2Priority4.md). Do not use the API inventory as evidence of vendor RPC security.

## Completion pass 2 — Priority 6 additions

`reactiveSelector` supports nested Boolean and scalar comparison expressions; `switchSubgraph` selects one of up to 16 compiled native subtrees. `agent:checkpoint([references])` and `agent:restoreCheckpoint(data[,restart[,references]])` support stable reference maps in schema 2. `Deathmatch.getPublicStatus`, `bindScoreboard`, `checkpoint`, and `restoreCheckpoint` support authoritative match metadata synchronization and restoration. Server recipe simulations may attach native compiled graphs through their server-only simulation handles. See Completion2Priority6.md for details and authority requirements.

## Completion pass 2 — Priority 10 additions

`Network.getDeploymentPolicy()` reports the manifest-selected `development` or `recipeDirect` network policy. `Deployment.getLaunchOptions()` returns bounded non-secret role/address/listenAddress/port values. `Behavior.migrateLegacy(export[,aliases])` converts normalized legacy task data into a compiler-validated native definition with per-node mapping reports. See `Completion2Priority10.md` for migration constraints, deployment setup and security limitations.

## Completion pass 3 — Priority 3 additions

Identified physical items: `inventory:createInstance`, `getInstances`, `getInstance`, `exportInstance`, `captureInstance`, `restoreInstance`, `removeInstance`, `transferInstanceTo`, `equipInstance`. IDs are inventory-local; each instance has quantity one and a distinct native definition/slot pair. `inventory:editItemRecipe` and `applyAttachmentRecipe` support detached recipe authoring. Offline character/world archives support generated exact-slot `itemRules`. See Completion3Priority3.md for native restrictions, magic cast configuration, optional authored grenade fuse verification, and supported state adapters.

## Reactive AI and topology replacement (0.19.26)

See [Completion3Priority6.md](Completion3Priority6.md) for reactiveSequence, per-branch abort policies, pure native predicates, Behavior.replace and tactical memory/task contracts.

## Presentation and development tooling (0.19.29)

See [Completion3Priority9.md](Completion3Priority9.md) for `element:bindData`, `unbindData`, `setRows`, `selectKey`, `getSelectedKey`, hierarchical `Audio.createBus`, `bus:getEffectiveGain`, `getParent`, `mesh:replaceTopology`, and `Diagnostics.getReport`.

## Signed-only deployment (0.19.30)

`Network.requiresSignedAdmission()` reports the immutable manifest option `deployment.requireSignedAdmission`. This requires `recipeDirect`; it rejects legacy ticket configuration and host mode. Configure an externally issued signed credential verifier before server startup. See [Completion3Priority10.md](Completion3Priority10.md) for deployment and qualification.
