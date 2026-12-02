# Stage 6 — Character locomotion, abilities and effects

## Scope and architecture

Stage 6 extends the Stage 5 `CharacterService.Record` with a scope-owned `CharacterControl` and Lua bindings. All character records, including spawned prefabs and attached scene characters, receive the same controls. UCC owns movement, physics, active abilities and effects; there is no parallel Lua simulation or inventory. `ScriptMovementAbility` feeds input into the native ability update phase, and `NavMeshAgentMovement` handles navigation. The runtime does not manually call `CharacterLocomotion.Move`, which would cause duplicate simulation. Native UCC events are queued on the existing `LuaEventBus`, not dispatched into a running VM.

Native package baseline: [Horizen Engine commit 3e71093](https://github.com/vovechkin02/Horizen-Engine/tree/3e71093811aadfde62387bc3ad0ce0365026dd20), `CharacterLocomotion`, `UltimateCharacterLocomotion`, `AbilityBuilder`, `CharacterBuilder`, `Ability`, `Effect`, `NavMeshAgentMovement`, the Agility and Climbing scripts. No package source has been changed. The repository currently contains first-person movement types; third-person catalog entries appear only if their corresponding native types are installed. When adding third-person packages, update `Runtime/link.xml` for their types. The bridge uses explicit named-type registration and cached public property descriptors, with targeted linker preservation. This still requires actual IL2CPP qualification.

## Example

```lua
local npc = await(Character.create({
    id = "npc_01", controller = "lua",
    perspective = "firstPerson", standardAbilities = true,
    health = true, position = Vector3.new(0, 1, 0)
}))
-- Native Start must run first; mutation APIs reject premature changes.
await(Time.nextFrame())
await(Time.nextFrame())

npc.locomotion:setProperty("MotorAcceleration", Vector3.new(3.2, 0, 3.2))
npc:setGravity(9.81, Vector3.new(0, -1, 0))
local jump = npc.abilities:get("jump")
jump:setProperty("Force", 8)
npc:on("abilityStarted", function(event)
    Log.info(event.type .. " started")
end)
npc:move(0, 1)
await(Time.wait(1))
npc:stop()
npc:jump() -- result depends on native conditions
```

The `move` command is persistent until stopped, overridden by navigation, or interrupted by the native ability system. Input is normalized to [-1,1] and is not meters/second. World-space input is world X/Z. `faceDirection` and `lookAt` supply a yaw command; `rotate`/`setRotation` perform an immediate UCC rotation. AI/Lua controllers only for scripted movement; player control continues through UCC input. Native animation, movement types, gravity, collision, active ability settings and speed-change abilities determine the actual result. `setSpeedMultiplier` configures `SpeedChange`, not a direct velocity setter. Do not call transform setters in a frame loop to implement movement.

## Lua API

All character instance methods use colon calls. Except where noted, the following methods are available on both the character and its `locomotion` table.

| Group | Methods |
| --- | --- |
| Queries | `getVelocity`, `getLocalVelocity`, `getInputVector`, `isGrounded`, `isAirborne`, `isMoving`, `isFalling`, `getHeight`, `getRadius`, `getMass` |
| Motion | `move(horizontal, forward, worldSpace?)`, `strafe(horizontal)`, `stop()`, `faceDirection(direction, degreesPerSecond?)`, `lookAt(position, degreesPerSecond?)` |
| Navigation | `moveTo(position)`, `getDestination()`, `hasArrived()`; requires initialized UCC NavMeshAgentMovement and a baked NavMesh |
| Forces | `addForce(vector, frames?, scaleByMass?)`, `addRelativeForce(...)` |
| Physics | `setMass`, `setGravity(amount, direction?)`, `setCollisionEnabled`, `setRootMotionEnabled(position, rotation?)`, `getRootMotionEnabled`, `getRootMotionRotationEnabled`, `setMovingPlatform(entityOrNil)`, `getMovingPlatform()` |
| State and configuration | `setSpeedMultiplier`, `getProperty`, `setProperty`, `getProperties`, `setState(name, active)` |
| Movement types | `getMovementType()`, `setMovementType(nameOrHandle)` |
| Immediate position/rotation | `setPosition`, `setRotation`; `teleport(position, rotation?)`, `setLocalPosition`, `setLocalRotation`, `translate`, `rotate` on the character only |
| Look | `setLookTarget(entityOrNil)` on the character only, requires UCC LocalLookSource |

`getProperties()` returns a list of descriptors `{name, type}`. Names are case-insensitive, so `force` resolves to `Force`, `gravity` resolves to `GravityAmount`. Properties must be on the explicit allowlist and have native public getters and setters of supported types. Supported values are booleans, finite numbers, integer values, enum names, strings, string lists, vector tables and layer masks. Some numeric ranges are checked. Only runtime-configurable native members are intended; values needing assets, initialized references, complex animation events, arbitrary private fields or component replacement are excluded. Native options applied after Awake are not equivalent to all editor-time configuration. Use preconfigured prefabs for initialization-sensitive settings. Direct entity scale/reparent operations and generic body/collider mutations are rejected for UCC characters to avoid bypassing the native controller.

### Abilities

`character.abilities:getAll()` includes normal and item abilities (except the bridge's private movement ability). `get(name, occurrence?)` returns a stable native handle or nil; occurrence is one-based. `add(name, options?)` accepts properties and returns a handle; `remove(handleOrName)`, `reorder(handleOrName, index)`, `start(handleOrName)`, `stop(handleOrName, force?)`, `stopAll()`, `isActive(handleOrName)` use native APIs. Start/stop return whether UCC accepted the operation, not a guarantee that an animation or movement completed. `getIndex()` is one-based within the native regular/item ability group, not the combined list. `sprint` maps to `SpeedChange`, `crouch` to `HeightChange` and `navigation` to `NavMeshAgentMovement`. Convenience methods on the character: `jump`, `crouch`, `sprint`, `roll`, `dodge`, `vault`, `hang`, `crawl`, `freeClimb`, `ladderClimb`, `shortClimb`, `interact`, `aim`, `reload`, `use`.

Each handle has `getType`, `getIndex`, `isActive`, `isEnabled`, `isConcurrent`, `ignoresPriority`, `canStart`, `canStop(force?)`, `start`, `stop(force?)`, `setEnabled`, `getProperty`, `setProperty`, `getProperties`. Handle identity is validated against the owning record and live native array membership. A removed ability handle is invalid. Do not use `canStart` as a substitute for `start`: the controller additionally checks priority, inventory, concurrency and other conditions.

Dynamic addition is append-only, uses native `AbilityBuilder` defaults, validates properties and required components, and runs native `Start` once after the character has started. Duplicate types are rejected except `Generic`. Item abilities require an initialized inventory. Some native types are discoverable but cannot be constructed independently (e.g. Ragdoll, MoveTowards, ItemEquipVerifier, vehicle/ride-specific abilities). Native prefabs can still expose their existing instances. Removal is limited to the last bridge-added entry of a native group, preserving cached core/index dependencies. Reorder only affects an inactive group and its bridge-added suffix, updating indices. Add-on abilities can require paired abilities, rig/animation configuration, input bindings and environmental geometry; registered types do not imply that arbitrary character configurations are playable.

### Movement types

`character.movementTypes:getAll()`, `get(name)`, `add(name)`, `set(nameOrHandle)`, `remove(nameOrHandle)`. Each handle supports `getType`, `isFirstPerson`, `isActive`, `activate` and the property descriptor interface. At least one valid movement type must remain installed; only inactive bridge-added types not referenced as a perspective default may be removed. Installed type aliases include `firstPersonCombat` and `firstPersonFreeLook`; third-person entries depend on the native package. Camera and perspective presentation are handled in the later camera stage.

### Effects

`character.effects:getAll()`, `get(name, occurrence?)`, `add(name, options?)`, `start`, `stop`, `isActive`, `remove` with the same stable handle semantics. Effect handles have `getType`, `getIndex`, `isActive`, `isEnabled`, `canStart`, `start`, `stop`, `setEnabled`, and the property descriptor interface. `Shake` is dynamically constructible, including `Duration`, `Target` (a named enum value), and `Force` (`{x=..., y=...}`). Existing `PlayAudioClip` and `BossStomp` instances are accessible; creation requires complex asset/scene setup and is intentionally rejected. Effects with camera targets require a configured camera. Removal is limited to the last bridge-added effect. The inspected vendor `TryStartEffect` sets the active index after incrementing the count, and `TryStopEffect` does not rewrite shifted indices. The bridge normalizes active indices around bridge-managed operations and in the local per-frame poll. This is not a full native-package fix; multiple native self-stopping effects within one simulation step still need vendor qualification/fixes.

### Type discovery and events

`Character.getTypes("ability" | "effect" | "movementType")` returns installed types as `{name, canAdd, properties}`. It never accepts a CLR type name. Catalog includes core UCC, the first-person Lean ability, 7 Agility tasks (Balance, Crawl, Dodge, Hang, LedgeStrafe, Roll, Vault), and concrete Climbing types (FreeClimb, LadderClimb, ShortClimb, TraversalClimb if concrete in installed revision). `Climb` is discoverable only when concrete. Actual availability depends on installed assemblies and compile symbols.

`character:on(name, callback)` and `once`, `off` reuse Stage 3 scoped events. Native ability, item-ability and movement-type events are named `abilityChanged`, `abilityStarted`, `abilityStopped`, `itemAbilityChanged`, `itemAbilityStarted`, `itemAbilityStopped`, `movementTypeChanged`, `movementTypeStarted`, `movementTypeStopped`. Payload `{type, active, index?}` uses the native group index at emission. `effectChanged`, `effectStarted`, `effectStopped` are observed changes (bridge actions emit promptly, automatic changes sampled at update; transitions entirely between polls may be missed). Other events: `groundedChanged`, `airborne`, `movingChanged`, `land` (fall height), `timeScaleChanged`, `characterActivated`, `movingPlatformChanged` (`{attached,name}`). Callbacks are deferred until the game is running and entity events are dispatched; subscriptions are removed with their target entity or owning scope. Native callback exceptions caused by a full event queue are contained, with a warning.

## Coverage and outstanding limitations

| Area | Status |
| --- | --- |
| Native character movement, query, force, gravity, root motion, platform control | Implemented using native methods; direct velocity setter intentionally omitted because UCC exposes read-only calculated velocity |
| Native scripted movement and NavMesh path requests | Implemented for AI/Lua; actual movement on baked navigation surfaces and animated rigs not qualified |
| Type registry, ability handles, activation, safe add/remove/reorder | Implemented with restricted mutation rules; arbitrary editor-equivalent native array rewriting not implemented |
| Agility / Climbing discovery and selected properties | Implemented; every add-on runtime scenario and required animator/scene setup not qualified |
| Effects | Existing instances exposed; dynamic Shake implemented; other effect creation and complete complex properties outstanding |
| Generic property descriptors | Implemented for selected scalar/enum/vector fields; arbitrary asset references and complex native fields remain outstanding |
| Native character events | Implemented; effect events sampled and no full native event coverage |
| Possession / camera / input reassignment | Deferred to Stage 9 |
| Inventory/health/combat-specific APIs | Deferred to Stages 7–8 |
| Network authority | Mutating Stage 6 operations refuse networked characters when the UCC networking symbol is defined. Full networking adapter is a later stage. |
| Lua-defined custom abilities and effects | Later custom-node/extension work; not implemented here |
| Stage 5 parity gaps | Not closed by Stage 6 |

## Verification

Use `Horizen > Setup Sample Game`, then Play Mode, and run all existing and new EditMode/PlayMode tests. No Unity Editor or C# compiler is available in the delivery environment. Structural validation is not a compilation result. In Unity, additionally verify real movement and force application on ground, navigation on a baked NavMesh, all installed add-on abilities with required assets, simultaneous effect expiry, runtime stripping and IL2CPP builds. The sample only exercises minimal character configuration without requiring a visible rig or additional Addressable content.
