# Priority 4 — Remaining Behavior Designer core tasks

## Scope and coverage

Version 0.19.4 extends the supplied Priority 3 archive. All 45 previously outstanding concrete task paths from the Stage 15 source inventory now have explicit mappings. There are 511 explicitly mapped source entries and one implicit entry/root task, out of 512 source entries. See [Priority4TaskCoverage.md](Priority4TaskCoverage.md) for every source path. This is registration and implementation coverage, not proof of exact Behavior Designer semantics or a passing Unity test suite.

Unity Behavior 1.0.17 owns execution. No Behavior Designer runtime, vendor package changes, or new package dependencies are introduced. Native flow subclasses and typed CoreTaskNode adapters reuse the existing compiler, scheduler, entities, Addressables, presentation and persistence infrastructure.

## Native tree operations

`Actions/BehaviorTreeReference` accepts the existing inline `root` schema or a named registered root:

```lua
Behavior.registerSubgraph("calculate", {
    type = "Unity/Vector3/GetXYZ",
    args = {value = Vector3.new(1, 2, 3)},
    outputs = {x = "x", y = "y", z = "z"}
})
local graph = Behavior.compile({
    blackboard = {
        x = {type = "number", value = 0},
        y = {type = "number", value = 0},
        z = {type = "number", value = 0}
    },
    root = {type = "Actions/BehaviorTreeReference", name = "calculate"}
})
```

`registerSubgraph(name,root[,scope])` retains an immutable plain-data copy of the root (existing network codec bounds), and `unregisterSubgraph(name)` removes it. Expansion shares the caller's blackboard; use distinct IDs if referencing the same root more than once. Cycles, unknown references and graph size/depth violations are rejected. Compiled templates remain independent of registration lifetime. Named definitions must be registered before restoring a serialized graph. Native authored external BehaviorGraph asset execution remains Priority 6 work.

`Actions/StartBehaviorTree` takes `target` (defaults to Self), `waitForCompletion`, `synchronizeVariables` (both booleans); `StopBehaviorTree` and `RestartBehaviorTree` take `target`. Only live Horizen-owned offline graph agents can be controlled. Start can wait for completion, with compatible same-name blackboard values copied into the target except Self. Self-wait is rejected. Stop ends the tree, rather than pausing legacy Behavior Designer state. Restart restarts the same native graph. Commands are deferred outside graph traversal; if the task ends before a queued command runs, the command is canceled. A self-stop or self-restart can end its requesting task, so a terminal result is not guaranteed observable in that graph. No legacy multi-tree group selector is exposed.

`Composites/SelectorEvaluator` takes `children`. It rechecks higher-priority branches while a lower-priority branch is running; a viable candidate replaces the previous branch using native StartNode/EndNode. Earlier branches can have side effects, so prefer condition-first branches. Reevaluation is at most once per frame and does not reproduce the legacy global conditional-abort manager.

`Decorators/Interrupt` takes a unique active `key` and `child`. `Actions/PerformInterruption` takes `target`, `key`, `success`. It requests a terminal result for the matching active decorator, which interrupts its child at its next native tick. One request targets one key; stale/nonactive keys fail. This is bounded, targeted interruption, not an immediate recursive native graph termination or legacy array of task references.

## Typed accessor operations

`Behavior.getAccessors()` lists registered native property names and value types, and approved zero-argument methods. No arbitrary reflection or CLR object access is added. The existing `Behavior.describeTask(path)` marks dynamic scalar signatures with `requiresValueType`; supply `valueType` at node level. Supported types are boolean, integer, number, string, vector2/3/4, quaternion, color and rect (where the declared member matches).

```lua
{type="Actions/Reflection/SetPropertyValue", valueType="number",
 args={member="Light.intensity",value=2}}
{type="Actions/Reflection/GetPropertyValue", valueType="number",
 args={member="Light.intensity"}, output="intensity"}
{type="Conditionals/Reflection/ComparePropertyValue", valueType="number",
 args={member="Light.intensity",value=2,operator="eq"}}
```

Field tasks target the existing nonreserved state field of a uniquely attached Lua component (`target`, `module`, `field`, with `value` for set/compare). Getter output and setter/comparison operand must match `valueType`; reserved `entity` and `config`, callable values, missing fields, ambiguous module instances and metatables are rejected. These are script-state field adapters, not unrestricted native field reflection. Comparisons support eq/ne and ordering for numeric types. Methods accept a literal allowlisted `member` and `target`; only explicit zero-argument, no-result methods are supported. Property/method selection is checked at compile time, and generic mutations reject network and UCC hierarchies. Arbitrary native reflection, overloaded methods, arbitrary arguments and return types remain intentionally unsupported.

## Unity tasks

| Task family | Additional interface |
|---|---|
| Animation/GetAnimatePhysics, SetAnimatePhysics | Native legacy Animation property; setter `value` boolean. |
| Animator/MatchTarget | `position`, `rotation`, `bodyPart`, `positionWeight`, `rotationWeight`, `start`, `end`; compatible humanoid Animator with root motion and normalized times required. |
| AudioSource/SetAudioClip, PlayOneShot | `address` AudioClip; PlayOneShot additionally takes `volume` 0–1. |
| Light/SetCookie | `address` Texture. |
| Renderer/SetMaterial | `address` Material, zero-based `slot`; independent cloned material, can replace a previous behavior-owned binding, not an active Lua Graphics binding. |
| GameObject/Instantiate | Addressable `address`, `position`, `rotation`, entity output. Lifetime is the source entity's scope, not merely the node activation. |
| GameObject/Destroy, DestroyImmediate | `target`; both defer normal entity destruction; only live owned entities can be destroyed. |
| GameObject/SetActive | `target`, `value`; deferred. |
| GameObject/SendMessage | `target`, `name`, `payload`; dispatches a deferred Lua entity event `message.<name>`, not arbitrary CLR SendMessage. |
| GameObject/GetComponent | `target`, `component` allowlist name, object output; requires one matching component. |
| Transform/SetParent | `target`, `parent` entity or nil, `worldPositionStays`; shared entity parenting validation, no cycles or cross-scene parenting. |
| Time/SetTimeScale | `value` 0–4; existing platform service restores on shutdown or multiplayer entry. |
| Vector2/GetXY, Vector3/GetXYZ | `args.value` vector, `outputs={x="varX",y="varY"[,z="varZ"]}`; distinct number outputs, validated before writing. |

Asset operations yield Running while loading. Cancellation closes the node's staging scope. Successful prefab instances transfer to their entity lease, clip/cookie assignments retain leases and restore original values on cleanup if still bound, material bindings reuse the existing presentation registry, and one-shot audio retains a deduplicated world lease to cover playback after node termination. Generic mutation is offline only. Native UCC and networked mutation remain restricted.

New `object` and `objectList` blackboards use UnityEngine.Object and List<UnityEngine.Object> for safe scene references. Lua accepts an entity handle or `{entity=handle,component="light"}` (and dense lists up to 128). Only allowlisted unique scene components are representable; arbitrary asset/CLR references are not exposed. Destroyed/unsupported references read as nil (list snapshots omit them). SetSharedObject/List copies reference values or list structure. CompareSharedObject/List checks native identity/order. Existing transform and entity types remain unchanged.

## PlayerPrefs compatibility tasks

All ten original PlayerPrefs paths are mapped. `GetFloat`, `GetInt`, `GetString` take `key`, `default` and typed output; Set variants take `key`, `value`. HasKey tests existence; DeleteKey and DeleteAll remove preference entries. The compatibility store uses the Stage 19 atomic checked record format in the game's separate `behavior-preferences` directory, not Unity global PlayerPrefs. Save validates the store because writes are already synchronous and flushed. DeleteAll cannot erase game saves, profile records or normal Storage namespaces. Keys are bounded; incorrect types fail conversion. This adapted store is not a migration of preexisting Unity PlayerPrefs.

## Verification and remaining limits

`PriorityFourRuntimeTests` compiles every one of the 45 new source paths, checks reflection allowlists, named-reference cycles and multi-output schemas. `PriorityFourBehaviorTests` checks native graph execution, field and property adapters, object references, preference tasks, cross-tree start/wait/sync, reevaluation and interruption, deferred entity mutations and Addressable leases. The updated default sample demonstrates named subgraph expansion and vector extraction. The same Stage 18 sample asset fixtures are reused.

No Unity Editor or C# compiler is available in the delivery environment. Structural C# checks, Lua syntax checks, coverage cross-check and ZIP integrity do not prove compilation or runtime behavior. All new tests are included but not run. Qualify native graph clone linkage, legacy Animation, humanoid Animator.MatchTarget, cookie/audio/material restoration, interruption and selector timing, filesystem recovery, and IL2CPP before shipping. Core path mapping coverage is complete, but semantic differences above and the earlier Stage 15 adaptations remain; full third-party behavioral equivalence is not claimed. Priority 5 will address Movement Pack and Deathmatch AI behavioral parity. Stage 20 has not started.
