# Stage 15 — Behavior Designer core task conversion

## Implementation scope

The Stage 14 native Unity Behavior 1.0.17 graph compiler is extended with typed task adapters and native composite/decorator subclasses. Unity Behavior still owns node traversal, ticking, interruption and execution. No Behavior Designer runtime API, separate behavior-tree interpreter or vendor package modification is introduced.

The repository task inventory (commit `3e71093811aadfde62387bc3ad0ce0365026dd20`) contains 512 C# source entries under `Assets/Behavior Designer/Runtime/Tasks`. The delivered compiler maps 466 of these entries through 444 source-matched leaf adapters and 22 flow aliases. Four extra leaf adapters are available. There are 46 unmapped source entries, including the implicit entry/root task. See [the per-task coverage audit](Stage15TaskCoverage.md). These figures count registrations, not verified behavioral equivalence.

## Typed task nodes

`Behavior.getTypes()` returns all recognized graph node types. `Behavior.describeTask(path)` returns `args` (argument-name to type map) and `output` (type or nil) for registered leaf adapters. All arguments are typed literals or `{var="blackboardName"}` references. Required arguments must be supplied, except `target`, which defaults to the agent's `Self` entity. Output is the name of a writable blackboard variable of the exact declared type. Existing Stage 14 node schemas remain valid.

```lua
local graph = Behavior.compile({
    name = "Core Task Example",
    blackboard = {result = {type = "integer", value = 0}},
    root = {type = "Composites/Sequence", children = {
        {type = "Unity/Math/IntOperator",
         args = {a = 6, b = 7, operator = "multiply"}, output = "result"},
        {type = "Actions/Log", message = "Calculation completed"}
    }}
})
local agent = Behavior.attach(entity, graph)
Behavior.release(graph)
```

The catalog covers mathematics, vectors, quaternions, strings, shared variables, time queries, transforms, object queries, physics and collision queries, input, rigidbodies, colliders, character controllers, lights, animation, audio, particle systems, NavMesh agents and Timeline control. Component and object operations use typed calls rather than arbitrary CLR reflection. Mutation targets must be registered local entities; generic component mutations on UCC character hierarchies are rejected. The UCC-specific equivalents are Stage 16 work. Task errors return Failure. Inputs and outputs remain bounded.

## Flow nodes

Aliases match Behavior Designer task paths (for example `Composites/RandomSequence`, `Decorators/ReturnFailure`). The flow-specific schemas use `children` for composites and `child` for decorators. `randomSequence` and `randomSelector` optionally accept `seed`. `prioritySelector` and `utilitySelector` use `scores`, a dense array of number operands aligned with the children; utility scores are sampled each tick. `parallel` fails early on a failed child. `repeater` uses `count` (zero means unlimited) and `endOnFailure`. `conditionalEvaluator` uses `variable`, `operator`, `value`, and optional `reevaluate`; `taskGuard` uses `key`, `maxAccess`, and `wait`, with a semaphore local to the agent. `stackedConditional` accepts `comparison` (`all` or `any`) and `children`. These are native graph nodes, not Behavior Designer task objects. The legacy conditional-abort manager and arbitrary cross-tree interruption are not reproduced.

## Blackboard and signals

New native blackboard types are `vector2`, `vector4`, `color`, `rect`, `transform`, `entityList`, and `transformList`. Transforms cross the Lua boundary as entity handles. Entity lists are dense and capped at 128 elements. `agent:signal(name[,payload])` submits a bounded string signal. `Actions/SendEvent` uses `target`, `name`, `payload`; `Conditionals/HasReceivedEvent` uses `target`, `name`, and a string output. Physics event adapters consume buffered collision or trigger records with an optional empty tag filter supplied as `tag=""` and an entity output. The buffer has a fixed capacity; it is not Behavior Designer's arbitrary multi-argument event mechanism. Agent scope disposal releases the relay and native graph resources.

## Qualification and remaining work

- Run the full EditMode/PlayMode suite, including `StageFifteenRuntimeTests` and `StageFifteenBehaviorTests`, after importing into Unity. Run the updated sample through **Horizen > Setup Sample Game**; check the Stage 15 completion log.
- The adapter and flow implementations were statically checked only. Native managed-reference cloning, custom-node serialization, physics callbacks, component operations and IL2CPP stripping still require execution and qualification.
- Stage 15 is not complete parity. Unmapped tasks include reflection, tree references/control, arbitrary object and asset lifecycle, persistence, global time mutation, reparenting, some animation operations, generic object variables and multi-output vector extraction. The coverage audit names every outstanding source entry. Some mapped operations intentionally use different signatures or timing (e.g. Input System actions, buffered signals, explicit priority scores and agent-local guards).
- Stage 16 adds Movement Pack, UCC and Deathmatch AI tasks; Stage 17 adds custom Lua nodes and multiplayer AI. Offline-only graph execution remains in force. Carry forward the Stage 15 gaps rather than treating the registration count as complete parity.
