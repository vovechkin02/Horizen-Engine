# Stage 2 — assets, modules, scheduling and ownership

Horizen 0.2.0 builds on the Stage 1 lifecycle. Stage 1's manifest and entry-module contract remain valid. Stage 2 changes `main` to a schedulable coroutine and adds engine-owned asynchronous operations. See Stage1.md for the historical Stage 1 specification; this document supersedes it where the contracts differ.

## Startup and execution

1. The persistent native host loads the local manifest, applies runtime settings and starts a real-time startup deadline.
2. `StartupContentLoader` queries the configured script label, loads each TextAsset through its resource location, copies its source and releases the query/load requests. It loads the entry TextAsset separately, then preloads optional asset labels into the game resource scope. No synchronous Addressables wait or thread-pool execution is used.
3. `LuaRuntime` creates one MoonSharp VM, installs explicitly registered APIs, and creates a `LuaModuleCache` containing those sources. The entry chunk is evaluated synchronously and must return the Stage 1 game table.
4. `main(context)` starts immediately in an engine-managed coroutine. If it yields an operation, the game remains `Starting`. `update`, `fixedUpdate`, `lateUpdate` and normal application event callbacks run only in `Running`. They remain synchronous. `shutdown` and `onError` are synchronous and best effort.
5. The host pumps operations and waiting jobs during Update and FixedUpdate. New tasks begin during a subsequent Update. Fixed-frame waits resume during FixedUpdate; frame waits during Update. The initial host Update does not also advance the scheduler after calling main.
6. On shutdown/fault the game attempts its shutdown callback once, cancels pending tasks/requests, and closes its resource tree. Startup and in-flight request ownership is released even if loading or Lua fails. Unity's application settings are restored.

The startup deadline covers content loading and asynchronous main. Native runtime asset requests use the same configured timeout, measured in unscaled scheduler time. An asset timeout does not forcibly interrupt Addressables' underlying transfer; it stops the Horizen operation and releases its owned handle. The native instantiate wrapper arranges to release an instance created after cancellation. Prefab Awake/OnEnable side effects may still occur before a cancelled instantiate is released; only trusted prefabs should be instantiated. Stage 3 will introduce explicit entity creation and activation contracts.

## Manifest additions (schema 1)

| Field | Meaning |
|---|---|
| `engineVersion` | `0.2.0`; Stage 1 manifests targeting `0.1.0` are also accepted |
| `scripts.modulePrefix` | Defaults to `scripts/`; slash-delimited identifier segments ending in `/` |
| `scripts.moduleLabel` | Optional Addressables label for startup Lua TextAssets; omit or use empty string for no module preload |
| `assets.preloadLabels` | Optional array of labels for assets retained for the game lifetime |
| `settings.startupTimeoutSeconds` | Bounds startup and each runtime asset request; 1–600 seconds |

Use distinct, case-sensitive addresses and keep **Include Addresses in Catalog** enabled for module groups. The script label is expected to resolve to TextAsset locations with a unique `PrimaryKey` matching the configured prefix. Duplicate module keys and empty/missing script labels (when explicitly configured) are rejected. Use labels consisting of loadable Unity assets (not scenes) for `preloadLabels`.

## Lua modules

`require("Characters.player")` resolves `scripts/Characters/player`. The source must be preloaded, or previously loaded with `Modules.load`. The cached value is the module's returned value; nil becomes true. A module executes once after successful initialization. Module code cannot await while initializing; declare functions at the top level and use them from main/tasks. Cyclic imports and missing modules produce Lua errors; failed initialization is not cached. Do not `require` the entry script itself. Source cache and module values persist until game shutdown. Optional modules are trusted game content, not a mod sandbox.

```lua
local Player = require("Characters.player")
local optional = await(Modules.load("Campaign.chapter1"))
```

`Modules.load(name[, scope])` returns a task that loads source asynchronously if necessary and calls the same `require` cache. It can be used with Task.all/any; concurrent requests may load the same immutable source more than once, but initialization still occurs once. Closing the request scope does not unload modules already cached in the VM. There is no filesystem module search, live reload or remote-code trust management at this stage.

## Operations and scheduler

All asynchronous functions return an opaque operation table. Do not edit it or manufacture one. `await(operation)` can be used only in main and scheduled Lua tasks; it returns the operation value or raises a Lua error. Use `pcall(function() return await(operation) end)` for recoverable errors. Even an already complete operation is resumed at a later scheduler pump. Tasks return one meaningful result; no implicit threading or raw coroutine API is exposed.

| Function | Contract |
|---|---|
| `Task.start(fn[, scope])` | Queue Lua function, return task handle |
| `Task.cancel(handle)` | Cancel pending task/operation, return whether cancelled |
| `Task.status(handle)` | `pending`, `succeeded`, or `failed` (including cancellation) |
| `Task.getError(handle)` | Error string or nil |
| `Task.all({handles...}[, scope])` | Fail on error; otherwise ordered result table with `count` (nil results leave holes) |
| `Task.any({handles...}[, scope])` | Return `{index, value}` for a completed operation, or raise its error; ties use input order |
| `Time.wait(seconds[, scope])` | Scaled game time; even zero waits at least one frame |
| `Time.waitRealtime(seconds[, scope])` | Unscaled game time |
| `Time.nextFrame([scope])` | Next Update |
| `Time.nextFixedUpdate([scope])` | Next FixedUpdate |
| `Time.getTime()` | Scaled elapsed scheduler seconds |
| `Time.getRealtime()` | Unscaled elapsed scheduler seconds |

`Task.all` and `Task.any` do not cancel other operations on completion or failure. Cancellation of a waiting task abandons the coroutine; it does not automatically cancel an independently owned operation, so another waiter can still consume it. Close a dedicated scope to cancel all operations and tasks owned by it. Cancellation is cooperative between coroutine resumes; native callbacks and running Lua code are not interrupted in the middle of a call. Handle errors by awaiting or querying them. Background task failures are stored in their result; instruction-budget violations are fatal to the game to prevent an interrupted module initializer from corrupting shared VM state.

Each coroutine resume and synchronous callback has the manifest instruction budget. At most 256 scheduled jobs and 1024 pending native operations are accepted; this is a bounded queue, not a guarantee of a per-frame CPU budget. Unity and native library calls cannot be forcibly preempted. Do not use these APIs as an isolation boundary for untrusted scripts.

## Asset API

| Function | Result |
|---|---|
| `Assets.load(address[, type[, scope]])` | Asset handle, default type `object` |
| `Assets.preload(address[, type[, scope]])` | Same ownership as load |
| `Assets.preloadLabel(label[, scope])` | One handle retaining the group's assets |
| `Assets.instantiate(address[, scope])` | Handle retaining a prefab instance |
| `Assets.exists(key[, scope])` | Boolean |
| `Assets.getLocations(key[, scope])` | Array of catalog primary keys |
| `Assets.getDownloadSize(key[, scope])` | Bytes still to download |
| `Assets.downloadDependencies(key[, scope])` | True on success |
| `Assets.getText(handle)` | Text contents; only a live `text` handle |
| `Assets.release(handle)` | Idempotently release asset, label or instance |
| `Assets.releaseInstance(handle)` | Release an instance handle only |
| `Assets.isReleased(handle)` | Boolean; use to detect scope disposal |

All functions above the text accessor are asynchronous. The supported asset types are `object`, `text`, `prefab`, `texture`, `sprite`, `audio`, `material`, `animationClip`, `animatorController`, and `scriptableObject`. Lua receives opaque handles with informational `address` and `type` fields, not arbitrary Unity objects. Native services can resolve a handle to its `AssetLease` and typed Unity value; for text, the value is a copied string. A distinct successful load owns a distinct Addressables reference. No second asset cache is required, since Addressables manages shared dependencies. Scene assets are outside this API and will use dedicated scene ownership in Stage 4.

## Resource scopes

```lua
local level = Resources.createScope("level")
local props = await(Assets.preloadLabel("level-props", level))
local crate = await(Assets.instantiate("prefabs/crate", level))
local task = Task.start(function()
    local data = await(Assets.load("data/level", "text"))
    Log.info(Assets.getText(data))
    await(Time.wait(5))
end, level)
Resources.close(level)
assert(Assets.isReleased(crate))
```

`Resources.createScope(name[, parent])` creates a child of the current task scope or game scope. `Resources.close(scope)` closes recursively in reverse acquisition order; repeated closes are harmless. `Resources.isClosed(scope)` reports state. By default, requests made inside a task inherit its owning scope; requests made outside a task use the game scope. A task finishing does not close its scope (which may be shared and contain results used by the caller). Explicitly close shorter-lived scopes. Native `ResourceScope.Track(IDisposable)` and detachable registrations allow future scene, entity, component and session services to integrate their own lifetimes without changing the scheduler.

## Stage boundary

Stage 2 does not implement entity/component scripting, Unity scene transitions, UCC character bindings, Unity Behavior, NGO networking, or game-state management. Asset handles are intentionally not entity handles yet. Automatic Unity scene/entity ownership and lifecycle event routing will be introduced in Stages 3–4. No third-party source or package manifest is changed.
