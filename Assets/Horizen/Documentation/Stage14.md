# Stage 14 — Native Unity Behavior runtime graph compiler

## Architecture and compatibility

Horizen compiles Lua tables to actual `Unity.Behavior.BehaviorGraph` ScriptableObjects, each with a native graph module, native root node, linked native child nodes, node GUIDs, parent links and native typed `BlackboardVariable<T>` objects. `BehaviorGraphAgent` initializes a unique graph instance and performs all execution using Unity Behavior's own Start/Update/End lifecycle. Horizen observes statuses and blackboard values; it does not tick a separate behavior interpreter or simulate native node semantics.

The project lock at commit `3e71093811aadfde62387bc3ad0ce0365026dd20` resolves `com.unity.behavior` 1.0.17. The adapter targets this exact package layout. Reference: [Unity Behavior 1.0.17 source mirror](https://github.com/needle-mirror/com.unity.behavior/tree/1.0.17), in particular `Runtime/Execution/BehaviorGraph.cs`, `BehaviorGraphModule.cs`, `Components/BehaviorGraphAgent.cs`, `Node.cs`, `Runtime/BlackboardReference.cs`, `Execution/Blackboard/Blackboard.cs` and the native node and condition implementations. Unity Behavior's graph module, constructors and built-in node classes are internal. A small `NativeBehaviorAdapter` isolates fixed-name internal reflection; Lua cannot access reflection, arbitrary type names or CLR objects. The bridge preserves these members and the GUID assembly in `link.xml`. This is a version-pinned integration, not a promise of compatibility with future package revisions. No package source or project manifests have been changed.

## Example

```lua
local template = Behavior.compile({
    name = "Guard Logic",
    blackboard = {
        alerted = { type = "boolean", value = false },
        state = { type = "string", value = "idle" },
        delay = { type = "number", value = 0.5 }
    },
    root = { type = "selector", id = "decision", children = {
        { type = "sequence", children = {
            { type = "condition", variable = "alerted", operator = "eq", value = true },
            { type = "set", variable = "state", value = "alert" }
        }},
        { type = "sequence", children = {
            { type = "wait", seconds = { var = "delay" } },
            { type = "set", variable = "state", value = "idle" }
        }}
    }}
})
local guard = await(Character.create({controller = "ai", health = false, standardAbilities = false}))
local agent = Behavior.attach(guard, template, {start = false, blackboard = {alerted = true}})
agent:start()
Log.info(agent:get("state"))
Behavior.release(template)
```

A template is immutable after compilation; changes to the original Lua definition do not affect the compiled graph. Each attachment owns a separate source clone and the native agent's runtime instance. The native blackboard's `Self` is the owning entity, and is read-only through Horizen. Each instance has its own typed variables, linked operands, node states and local overrides. `Behavior.release` releases a template without affecting attached instances. A native 1.0.17 repeat count is not Unity-serialized; the adapter restores it on the runtime instance after the clone. It also checks topology and native variable linkage before starting the graph.

## API

| API | Contract |
| --- | --- |
| `Behavior.getTypes()` | Sorted list of supported Lua node aliases. |
| `Behavior.compile(definition[,scope])` | Compiles and owns a native source graph; returns opaque template table (`name`, `nodeCount` are informational). |
| `Behavior.release(template)` | Releases a live template. |
| `Behavior.attach(entity,template[,options[,scope]])` | Creates and initializes a native agent on an active offline entity. `options.start` defaults to true; `options.blackboard` contains per-instance initial values. |
| `Behavior.get(entity)` | Existing live Horizen agent handle or nil. |
| `Behavior.detach(entity)` | Removes a Horizen-owned agent, returns whether found. Native component destruction is deferred until end of frame. |
| `agent:isAlive()`, `getEntity()` | Lifetime and owner identity. |
| `agent:start()`, `stop()`, `restart()` | Native lifecycle; stop disables automatic agent ticking. Restart resets execution but retains current blackboard values. |
| `agent:isRunning()`, `getStatus()` | Native running state, and root status (`Stopped`, `Uninitialized`, `Running`, `Waiting`, `Success`, `Failure`, `Interrupted`). |
| `agent:getNodeStatus(id)`, `getNodes()` | Individual native statuses, list of `{id,nativeType,status}`. Missing node ID returns nil. |
| `agent:get(name)`, `set(name,value)` | Read/write native typed blackboard variables. |
| `agent:getBlackboard()` | Snapshot of `{name = {type,value}, ...}`. |
| `agent:detach()` | Disposes the agent and its native graph resources. |

All agent methods use colon syntax. Definitions and options are plain tables; unknown keys are rejected. The root is automatically wrapped in Unity Behavior's On Start modifier. Optional graph `repeat = true` restarts on completion according to native On Start semantics (bounded to one repeat per frame). `id` is optional on every node; by default, IDs use one-based hierarchical paths, e.g. `1.2`. IDs must be unique. A graph accepts up to 256 user nodes, depth 24, up to 64 children per composite, and 128 user blackboard variables. At most 128 live templates and 256 agents per VM. Lua tables cannot contain cycles or reuse a node table at multiple graph locations; construct fresh node definitions to reuse structure.

Blackboard declaration types: `boolean`, `integer` (signed 32-bit), `number` (finite float), `string` (up to 4096 characters), `vector3`, `quaternion`, `entity` (native GameObject reference, using an opaque entity handle or nil). Use `{var = "name"}` for linked operands; any other operand is a literal of the required type. Linked operands reference the same native instance variable, not a copied initial value. Entity values are references, not ownership transfers; a destroyed entity reads as nil. `Self` is reserved. Graph variables are local, not shared assets or replicated network variables.

## Native node catalog

| Alias | Options | Native implementation |
| --- | --- | --- |
| `sequence` | `children` | SequenceComposite |
| `selector` | `children` | SelectorComposite |
| `parallelAll` | `children` | ParallelAllComposite (waits for all) |
| `parallelAny` | `children` | ParallelAnyComposite (first terminal result) |
| `parallelAnySuccess` | `children` | ParallelAnySuccess (first success or all fail) |
| `random` | `children` | RandomComposite |
| `inverter` | `child` | InverterModifier |
| `succeeder` | `child` | SucceederModifier |
| `repeat` | `child`, optional `count` (0 = infinite) | RepeaterModifier |
| `timeout` | `child`, `seconds` | TimeOutModifier |
| `cooldown` | `child`, `seconds` | CooldownModifier |
| `wait` | `seconds` | WaitAction |
| `waitFrames` | `frames` | WaitFramesAction |
| `waitRange` | `min`, `max` | WaitRangeAction |
| `set` | `variable`, `value` | SetVariableValueAction |
| `condition` | `variable`, `operator`, `value` | ConditionalGuardAction + VariableComparisonCondition |
| `log` | `message` | LogMessageToConsoleAction |
| `success` | none | WaitAction with zero duration |
| `failure` | none | InverterModifier wrapping zero-duration WaitAction |

Condition operators: `eq`, `ne`, `gt`, `lt`, `ge`, `le`. Ordering is restricted to number and integer variables. Native Unity Behavior defines exact comparison and scheduling semantics. Literal and initial linked durations must be nonnegative. For linked durations and ranges, keep subsequent values valid as native nodes read them; the graph does not constrain later blackboard mutations. The native graph runs in Unity frame time, not the Lua scheduler clock. Graph attachment and lifecycle calls are synchronous; use `Task.start` / `await(Time.nextFrame())` to wait for native progress. `BehaviorGraphAgent.Update` is the only graph tick source.

## Events, lifetime and authority

`Events.on("behavior.statusChanged", ...)` and `Events.on("behavior.blackboardChanged", ...)`, or `entity:on` with the same names, observe changes on engine update. Payloads include `entity`, `agent` and either `status`, `previous`, or `name`, `previous`, `value`. Changes are sampled once per engine update; multiple native changes between samples can be coalesced. Events are deferred, and the entity's script lifecycle still follows Stage 3. The agent is removed when its owning scope or entity scope closes. On application shutdown, native agents and graph resources are released before the VM and entities. Closing a template scope alone does not destroy an agent attached to another scope. Entity deactivation stops a graph; explicitly start it again after reactivation. Existing editor-authored agents are not replaced. Wait a Unity frame after detach before attaching a replacement. External native graph reassignment is unsupported and invalidates the Horizen agent.

Stage 14 graph execution is offline only; no network-bound entity, hierarchy containing NetworkObjects, or active NGO/cloud session can receive a new graph. Existing Horizen agents stop on the next engine update if a session starts. The native package conditionally derives BehaviorGraphAgent from NetworkBehaviour when NGO is installed, so this restriction also avoids dynamically changing NetworkBehaviour layouts on spawned prefabs. Network-aware AI is Stage 17.

## Remaining scope and qualification

- Stage 14 is the native compiler foundation. It does not implement all Behavior Designer tasks, Movement Pack, UCC/Deathmatch tasks, arbitrary native node types, subgraphs, event channels, custom Lua node callbacks, authored graph Addressable loading or a graph authoring/editor export system. Stage 15–17 cover the planned task migrations and Lua node/AI integration. Native movement nodes that bypass UCC's movement pipeline are not exposed here.
- The package's internal construction surface is verified against the 1.0.17 source mirror, not a compiled Unity installation. The exact graph clone and reference behavior requires real Unity execution; failures are checked and reported instead of falling back to a separate interpreter. IL2CPP generic serialization, native agent operation with NGO installed, and managed stripping need explicit player qualification.
- Run the existing sample setup, then the full EditMode/PlayMode suites. The sample compiles and runs a two-node native graph and releases its template before the agent completes. `StageFourteenRuntimeTests` validates schema, node catalog, malformed trees and scope release. `StageFourteenBehaviorTests` exercises actual graph execution with independent clones, native blackboard linkage, repeat, restart, node status, deferred notifications and cleanup. The tests are included but not executed here: Unity and a C# compiler are not available.
