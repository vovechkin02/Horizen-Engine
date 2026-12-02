# Stage 1 implementation specification (historical)

This document records the 0.1.0 contract. [Stage 2](Stage2.md) supersedes it for modules, scheduling, asset ownership and current versioning.

## Runtime ownership

`EngineBootstrapper` uses Unity's `SubsystemRegistration` and `BeforeSceneLoad` runtime initialization hooks to clear static state and create a persistent `EngineRuntime` GameObject. There is no game-specific MonoBehaviour to configure. `EngineRuntime` reads and validates the local manifest, applies frame settings, loads the entry TextAsset asynchronously via Addressables, copies its source and releases the operation handle. A real-time deadline bounds the startup wait. A pending handle is released on destruction/quit; releasing a handle does not necessarily cancel its underlying download.

`GameApplication` owns the lifecycle state machine, `LuaRuntime` owns the single MoonSharp VM, `LuaEntryPoint` validates and caches callbacks, and `LuaBindingRegistry` installs explicit native bindings. All Lua execution and Unity access remain on the main thread. The VM persists across scene changes until stop/fault. Application settings are restored during cleanup. The Unity low-memory event is unsubscribed during cleanup.

```
Created -> Starting -> Running -> Stopping -> Stopped
               |           |
               +-----------+--> Stopping -> Faulted
```

Startup or callback failures are fatal to gameplay dispatch. If the entry module exists, `onError(message)` is attempted. If main was entered, `shutdown("error")` is attempted exactly once even when main failed. Exceptions during error/shutdown handlers are logged independently. An entry module that cannot be loaded or validated cannot receive error callbacks. No gameplay callbacks execute after stop or fault. A fatal error leaves the player open with gameplay stopped for diagnostics; Stage 1 has no recovery UI. A normal requested quit is deferred until the active Lua callback returns; the first exit-code request wins. Unity ignores Application.Quit in the Editor, but Horizen still stops and cleans up its game runtime. Abrupt process termination cannot guarantee shutdown.

## Manifest contract (schema 1)

| Field | Meaning |
|---|---|
| schemaVersion | Required, 1 |
| id, name, version | Nonempty game identity strings |
| engineVersion | Exact supported engine version, currently 0.1.0 |
| scripts.entryPoint | Nonempty Addressables address, no surrounding whitespace |
| scripts.entryFunction | Required Lua identifier, normally main |
| settings.targetFrameRate | -1 or 1–1000 |
| settings.fixedTimeStep | Seconds, 0.001–1.0 |
| settings.runInBackground | Boolean |
| settings.instructionBudget | 1000–10000000 VM instructions per engine invocation |
| settings.startupTimeoutSeconds | 1–600 seconds of real time |

Provide every field as shown in the sample. The schema is intentionally small; future stages will introduce module preloading, role-specific entry points and additional asset configuration. Unknown JSON members are ignored by Unity JsonUtility; they do not imply implemented functionality.

## Lua lifecycle contract

The script chunk returns a table. Its configured entry function is required. All other callbacks are optional; if supplied they must be Lua functions. Callbacks are plain functions (not methods expecting implicit self); the engine caches them at startup. Top-level code should declare modules and functions rather than start game systems. `main` runs once. Returning from `main` starts ordinary frame dispatch, not process exit.

| Callback | Arguments | Semantics |
|---|---|---|
| main | context | Required; game startup |
| update | deltaTime | Rendered frame, scaled seconds |
| fixedUpdate | deltaTime | Fixed simulation step, seconds |
| lateUpdate | deltaTime | Late update phase, scaled seconds |
| onPause | none | Native application pause transition |
| onResume | none | Native application resume transition |
| onFocusChanged | focused (boolean) | Native focus transition |
| onLowMemory | none | Unity memory warning |
| onError | message (string) | Fatal callback failure, best effort |
| shutdown | reason (string) | Once on controlled teardown if main entered |

Callbacks do not run during startup, after shutdown, or once a quit request is pending. Native application pause/focus events are distinct from a future gameplay pause API. `shutdown` reasons include `requested`, `applicationQuit`, `destroyed`, `disposed` and `error`.

`context` fields: `gameId`, `gameName`, `gameVersion`, `engineVersion`, `platform`, `headless`. The last is derived from Unity's null graphics device.

## Stage 1 Lua globals

| API | Contract |
|---|---|
| Engine.version | Engine version string |
| Engine.gameId | Game identity string |
| Log.info(message) | Unity informational log |
| Log.warning(message) | Unity warning log |
| Log.error(message) | Unity error log (does not itself stop the game) |
| print(...) | MoonSharp output routed to the engine log |
| Application.quit([exitCode]) | Defer shutdown and request process exit; integer 0–255, default 0 |

The VM uses an explicit subset of Lua standard modules. System I/O, OS, debug, dynamic evaluation, file loading, require and user-created coroutines are not enabled in Stage 1. The engine uses MoonSharp coroutines internally to reject invocations that exceed their instruction budget. This is a guardrail, not a hard memory/time sandbox: native library operations and compilation cannot be fully bounded by VM instruction count. Treat shipped game scripts as trusted content; do not expose this runtime to untrusted mods without further isolation.

## Stage boundary

Only boot entry loading uses Addressables in this stage. The public asset resolver, module cache, require, await, general coroutine scheduler, scope ownership, entity scripts, scenes, character bridge, AI, UI and networking are later stages. No placeholder Lua globals advertise those systems. Synchronous lifecycle calls intentionally cannot yield; Stage 2 will replace this execution policy with scheduled startup tasks while preserving the `main(context)` contract.

## Package layout

- Runtime/Configuration: bootstrap manifest and validation.
- Runtime/Core: host, application lifecycle and logging.
- Runtime/Scripting: VM, entry module and API registration.
- Editor: Lua importer and explicit sample setup.
- Resources/Horizen: embedded startup manifest.
- Samples/Scripts: Addressable entry Lua script.
- Tests/EditMode: manifest and lifecycle tests against MoonSharp.
- Tests/PlayMode: real Unity host startup and scene persistence test.

Assembly definitions keep Editor dependencies out of the runtime assembly. The implementation intentionally uses explicit MoonSharp callbacks rather than broad CLR reflection. IL2CPP and platform qualification require a real Unity build.
