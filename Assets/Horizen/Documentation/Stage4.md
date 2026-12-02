# Stage 4 — Scenes, game states and game modes

## Scene management

All managed scene loads are additive. The bootstrap scene and persistent engine host are never unloaded by the scene service. Gameplay scenes must be registered in Addressables, not included as duplicate build scenes. The engine owns the native scene load handles until unloading; Lua receives VM-local handles. `activate` selects Unity's active scene, not delayed native activation (`activateOnLoad=false` can block other Unity async operations). Scene activation does not disable other loaded scenes.

| API | Result |
|---|---|
| `Scenes.load(address[, activate=true[, scope]])` | Operation returning a new scene handle; scope owns the pending request, not the loaded scene |
| `Scenes.transition(address)` | Operation: load or activate target, then unload previously active managed scene |
| `Scenes.activate(scene)` | Operation returning the scene handle |
| `Scenes.unload(scene)` | Operation returning true after unload |
| `Scenes.getActive()` | Active managed scene or nil for a native/bootstrap scene |
| `Scenes.find(address)` | Loaded scene handle or nil |
| `Scenes.getAll()` | Array of loaded managed scenes |
| `Scenes.isLoaded(scene)` | Whether a scene handle remains loaded |
| `Scenes.getAddress(scene)` | Immutable registered address |
| `Scenes.getScope(scene)` | Resource scope for scene-owned assets, tasks and entities |
| `Scenes.getRoots(scene)` | Entity handles for root objects (wraps existing scene objects without taking native ownership) |

```lua
local first = await(Scenes.load("scenes/menu"))
local level = await(Scenes.transition("scenes/arena"))
local scope = Scenes.getScope(level)
local player = await(Entity.spawn("prefabs/player", nil, scope))
local music = await(Assets.load("audio/arena", "audio", scope))
await(Scenes.unload(level))
assert(not player:isAlive())
assert(Assets.isReleased(music))
```

Duplicate loads of an address are rejected. A transition is exclusive while in progress; additional operations may be issued after it completes. Load failures preserve the previous active scene. Once the replacement is activated, unloading the old scene is not reversible; errors or cancellation during unload may leave the replacement active. Cancellation before the new scene completes requests cleanup when Unity's native operation finishes; it cannot cancel Unity's underlying async load. Scene service shutdown similarly initiates best-effort native unloads and does not block the Unity main thread. An explicit native unload by another Unity system invalidates registered handles/scopes but does not synthesize the full Lua lifecycle. Use the Horizen API for managed transitions.

`onSceneLoading`, `onSceneLoaded`, `onSceneActivated`, `onSceneUnloading` and `onSceneUnloaded` are optional callbacks on the main game module. They receive a scene handle and may run during startup. They are synchronous, non-yielding callbacks, like application updates. Loading/loaded/activated/unloading callbacks run in the scene's scope; unloading notification precedes cleanup. Unloaded callback runs in the game scope. During `onSceneLoading` the scene is not ready for entity creation. Global deferred events `scene.loading`, `scene.loaded`, `scene.activated`, `scene.unloading`, `scene.unloaded` are available via `Events.on`; they dispatch during the normal update phase after startup, so handles may already be stale when received.

Create a scene-scoped task or asset by passing `Scenes.getScope(scene)` or by creating it in a scene lifecycle callback. Scene scopes are service-owned; `Resources.close` rejects their direct closure, but children may be manually closed. New entities in a managed active scene default to its scope if they would otherwise be game-root-owned. Explicit scene scopes move spawned root entities into the intended scene; entities with other owners are additionally tracked by the actual scene. Cross-scene parenting is rejected to prevent ambiguous resource ownership. Entities owned by a scene become invalid when its scope closes. Native Unity components remain subject to Unity scene activation and destruction semantics.

## Game states and modes

Each channel has a registry of definitions and at most one active instance, with independent `self` and resources. There are no hardcoded game states or modes. State and mode instances can be active simultaneously.

| State API | Mode API | Result |
|---|---|---|
| `GameStates.register(name, definition)` | `GameModes.register(name, definition)` | Registers callbacks |
| `GameStates.set(name[, config])` | `GameModes.start(name[, config])` | Operation returning instance table |
| `GameStates.clear([reason])` | `GameModes.finish([result])` | Operation ending the active instance |
| `getCurrent()` | `getCurrent()` | Active name or nil |
| `getState()` | `getState()` | Active instance table or nil |
| `getAll()` | `getAll()` | Registered names |
| `unregister(name)` | `unregister(name)` | Removes inactive definition |
| `pause()`, `resume()` | `pause()`, `resume()` | Operations controlling channel updates |
| `isPaused()` | `isPaused()` | Whether active instance is paused |
| `dispatch(name[, payload])` | `dispatch(name[, payload])` | Operation invoking current instance's `onEvent` |

```lua
GameModes.register("deathmatch", {
    initialize = function(self, config)
        self.score = 0
        self.limit = config.limit
    end,
    start = function(self) Log.info("Match started") end,
    onEvent = function(self, name, payload)
        if name == "score" then self.score = self.score + payload end
    end,
    update = function(self, dt)
        if self.score >= self.limit then GameModes.finish("victory") end
    end,
    finish = function(self, reason) Log.info(reason) end,
    dispose = function(self) Log.info("Match resources released") end
})
local match = await(GameModes.start("deathmatch", {limit = 25}))
await(GameModes.dispatch("score", 5))
```

Optional callbacks: `initialize(self, config)`, state `enter(self, config)`/`exit(self, reason)`, mode `start(self, config)`/`finish(self, result)`, `update(self, dt)`, `fixedUpdate(self, dt)`, `lateUpdate(self, dt)`, `pause(self)`, `resume(self)`, `onEvent(self, name, payload)`, `dispose(self)`. The `self` table contains `name`, `scope`, `config`. Instance callbacks run in the instance scope and may schedule tasks, but may not yield. Transition operations are game-owned to avoid self-cancellation when an old instance is disposed. A new transition replaces the old instance (finish/exit then dispose and scope cleanup); it is not a state stack. Repeated starts create fresh state. A failed enter leaves no active instance and releases the failed scope. Queued transitions can be cancelled before execution. Do not start another transition on the same channel while one is pending; await the current operation or schedule work from a subsequent callback. Events `state.entered`, `state.exited`, `mode.entered`, `mode.exited` carry the instance table. Pause only stops that channel's frame callbacks; it does not pause physics, time, all tasks or network simulation. Shutdown finishes modes and states before cleaning up scenes, entities and the interpreter.

## Boundaries

This stage does not implement character factories, NGO scene synchronization, loading-screen UI, persistence of Lua instance state, or editor graph tooling. Those are later stages. Unity scenes remain authored as assets; loading and composing them is script-driven. Real Addressables and MoonSharp tests require Unity. No package or project manifest is changed by the archive itself.
