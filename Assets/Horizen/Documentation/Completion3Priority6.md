# Completion pass 3 — Priority 6: Native AI semantics (0.19.26)

This update builds on 0.19.25. It extends the native Unity Behavior compiler and tactical task catalog, without adding Behavior Designer as a runtime dependency or changing the NGO wire format.

## Reactive flows

`reactiveSelector` accepts an optional dense `branchAborts` array with one mode per child (`none`, `self`, `lowerPriority`, `both`). A higher-priority guard's rising edge can preempt a running lower branch only if the higher branch permits lower-priority aborts. The active branch's own false guard aborts it only in `self` or `both` mode. Existing graph-wide `abort` remains supported. `reactiveSequence` accepts one guard per child, and `abort` of `none` or `self` (default `self`). In self mode the active and earlier prerequisites are rechecked while running. A false prerequisite terminates the running child and fails the sequence. All execution remains within native graph nodes.

Read-only predicates can appear within existing `all`, `any`, `not` expressions and alongside scalar/Boolean comparisons. Supported predicates are `alive` (target entity), `withinDistance` (target, range), `visible` (target, range, angle, mask, offset), and `grounded` (self). Operands may link to typed blackboard variables; pure predicates do not execute arbitrary action nodes or write output variables. At most 32 native predicate occurrences are permitted per compiled graph. Visibility uses the actor's physics scene. Native authority and scope rules remain enforced by the graph service.

```lua
local definition = {
    blackboard = {target = {type = 'entity'}},
    root = {
        type = 'reactiveSequence',
        guards = {
            {predicate = 'withinDistance', target = {var = 'target'}, range = 20},
            true
        },
        children = {{type = 'success'}, {type = 'waitFrames', frames = 60}}
    }
}
assert(Behavior.validate(definition))
```

This is bounded scoped conditional reevaluation, not full Behavior Designer observer semantics. Arbitrary condition task side effects, nested observer scheduling and exact cross-composite abort timing are not reproduced.

## Deferred graph topology replacement

`Behavior.replace(entity, definition[, options])` returns an asynchronous operation yielding a new agent. The original must be a managed compiled graph without dynamic native subgraphs. `preserve` is `matching` (default), `exact` (identical names/types), or `reset`. `blackboard` supplies typed overrides; `start` optionally selects whether to start the new graph (otherwise preserves running state). Same-session native references are checked for liveness and list storage is copied. `Self` cannot be overridden. Node execution state, subscriptions and suspended Lua coroutines are not transferred.

```lua
local replacement = await(Behavior.replace(actor, definition, {
    preserve = 'matching',
    start = true,
    blackboard = {target = target}
}))
```

Preflight compilation and schema validation happen before the old graph stops. The scheduler rechecks authority and live values, stops and disposes the original, waits for Unity's deferred destruction and then attaches the replacement under its original owning scope. Old agent handles expire. An actor may have only one pending replacement; entity disposal, server scope disposal, detachment and possession transitions cancel it. Timeout is five seconds. Failure after detachment leaves the actor without its old graph; replacement is not an atomic native topology swap or execution rollback. Authored native graphs are not converted into server-safe managed graphs by this operation.

## Tactical behavior

- Noise investigation records the position at emission, and team memory is keyed by target rather than overwritten by every observation. The latest observation remains accessible via the existing recall APIs. `Deathmatch.getLastKnownPosition(actor,target)` retrieves a specific retained position. Memory is bounded and expires; it is not serialized as suspended task state.
- `Movement/AdvancedHearing` selects audible candidates based on recorded noise positions where available, retaining existing movement-based hearing fallback. `Movement/InvestigateLastKnown` navigates to a remembered snapshot with an explicit timeout. `Deathmatch/Actions/Team/RecallSpecificPosition` returns a typed position.
- `Movement/SeekWithWatchdog` accepts `destination`, `speed`, `arrival`, `timeout`, `stallTime`, and `retries`; uses native navigation with bounded progress checks and re-requests the goal if stalled. No teleportation or custom steering solver.
- `Deathmatch/Actions/Attack/FireBurst` uses native shootable Use and optional Reload abilities for the requested slot/action, targeting a visible opponent with a native look source. It observes magazine consumption, rather than generating hits, ammo writes or damage itself. It uses a task-local exclusive combat owner, bounded time (up to 30 seconds) and round target (1–64). Continuous automatic weapons may consume multiple rounds in one sample; the requested count is an observed threshold, not an exact firing cap. External magazine increases, changed equipment, invalid target or lost authority fail the task. Task-owned native abilities are stopped on exit where authority permits. Full grenade/fuse behavior and exact movement-pack steering remain outside this implementation.

Use `Behavior.describeTask(name)` to inspect the typed arguments of the new tasks.

## Raw legacy JSON extraction

`Tools/migrate_legacy_behavior.py` reads a standalone JSON export or Unity single-quoted `JSONSerialization` payload (as found in the original Behavior Designer demo asset). No legacy runtime assembly is required. For an asset with multiple payloads, choose `--index` explicitly. Inventory mode lists nodes, task types, serialized fields, variables and abort declarations without attempting conversion:

```bash
python Assets/Horizen/Tools/migrate_legacy_behavior.py EnemyBehaviorTree.asset report.json --inspect
python Assets/Horizen/Tools/migrate_legacy_behavior.py SimpleTree.asset migrated.lua
```

Normalization emits a data-only Lua module for `Behavior.migrateLegacy` and subsequent `Behavior.compile`. Reviewed conversions cover basic composites, selected decorators, repeater, Wait, Log, SetBool and IntComparison with supported local primitive and nullable entity variables. Raw binary data, unknown tasks, unsupported fields, non-instant nodes, global or property-mapped shared variables, and unreviewed raw abort semantics are rejected. Large inputs and duplicate JSON keys are rejected. The normalized migration API supports explicit reactive sequence guards and reviewed per-branch abort settings. A complex UCC demo asset may be inspectable but not automatically convertible; its missing semantics must be reviewed and authored explicitly.

## Qualification

Five new Unity test declarations cover typed predicate schemas, mixed abort modes, reviewed migration, deferred graph replacement, and an explicit NGO host fixture checking server recipe authority and historical noise memory. These require Unity compilation and Test Runner execution; the explicit fixture requires Setup Sample Game and rebuilt Addressables. Five Python migration tests exercise extraction, normalization and fail-closed input boundaries. The full Python test suite can be run with `python -m unittest discover -v` from Tools. Existing standalone launcher tests use mock executables.

No vendor source files, packages or project manifests have been modified. No wire format revision is required (protocol 25). Full native authored server graphs, complete Behavior Designer serialized asset migration, exact conditional-abort parity, complete tactical combat state machines and exact native steering require further work.
