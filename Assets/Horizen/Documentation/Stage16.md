# Stage 16 — Movement Pack, UCC tasks and Deathmatch AI

Stage 16 extends the Stage 15 typed native task catalog. The graph compiler produces real `Unity.Behavior.Action` nodes (`CoreTaskNode`) with native blackboard operands; the Unity Behavior agent schedules and ends these nodes. No Behavior Designer assembly, tree, manager, task, shared variable or interpreter is invoked. The existing Unity Behavior 1.0.17 adapter and all previous Lua APIs are retained. Source inventory: Horizen Engine repository commit `3e71093811aadfde62387bc3ad0ce0365026dd20`, `Assets/Behavior Designer Movement/Scripts/Tasks`, `Assets/Behavior Designer/Integrations/UltimateCharacterController/Scripts/Tasks`, and `Assets/Opsive/DeathmatchAIKit/Scripts/AI/{Actions,Conditions}`. The source inventory includes two abstract movement bases, not runnable tasks. See `Stage16TaskCoverage.md` for each mapping and its differences.

## API and authority

Use `Behavior.getTypes()` and `Behavior.describeTask(path)` to discover every typed argument and output. All leaf nodes use `{type=path,args={...},output="blackboardName"}`. `output` is mandatory for tasks with a result, absent otherwise. Arguments are literals or `{var="name"}` references. Only `target` defaults to the native `Self` GameObject; all other arguments must be supplied. A target or candidate is an entity handle, not an arbitrary CLR object. Native indices (`slot`, `action`, `group`, item set `index`) are zero-based. Item IDs and category IDs in these adapters are nonnegative signed 32-bit integers; larger uint IDs are not yet supported by the blackboard schema. All behaviors remain offline-only, and networked entities cannot be mutated. Stage 17 will implement network-aware AI. UCC tasks require registered, initialized characters. Movement and Deathmatch combat additionally require an AI/Lua controller, not a player controller.

```lua
local graph = Behavior.compile({
    name = "Guard perception",
    blackboard = {
        enemies = {type="entityList", value={}},
        enemy = {type="entity"},
        goal = {type="vector3", value=Vector3.zero()}
    },
    root = {type="sequence", children={
        {type="Movement/CanSeeObject", args={
            candidates={var="enemies"}, distance=30, angle=100,
            mask=-1, offset=Vector3.new(0,1,0)
        }, output="enemy"},
        {type="UCC/SetAimTarget", args={subject={var="enemy"}}},
        {type="Movement/Pursue", args={subject={var="enemy"},
            speed=4, arrival=8, prediction=0.5}},
        {type="Deathmatch/Actions/Attack/Attack", args={
            subject={var="enemy"}, slot=0, action=0, distance=15,
            angle=120, mask=-1, offset=Vector3.new(0,1,0), duration=1
        }}
    }}
})
-- Attach to a registered AI character with native health, inventory, authored
-- weapon action, local look source and navigation on a baked NavMesh.
local agent = Behavior.attach(character, graph, {start=false, blackboard={enemies=enemyEntities}})
agent:start()
```

## Movement and perception

- `Movement/Seek`: `destination`, `speed`, `arrival`.
- `Movement/MoveTowards`: same arguments; ordinary entities use frame-scaled transform motion only if not controlled by a rigidbody, character controller or NavMeshAgent. UCC uses its scripted input ability, so speed is a normalized input magnitude (clamped to 1), not meters/second. `RotateTowards`: `position`, `degreesPerSecond`, `tolerance`; UCC uses its native facing command.
- `Follow`, `Pursue`, `Flee`, `Evade`: `subject`, `speed`, `arrival`; Pursue additionally `prediction` (seconds), Flee/Evade additionally `distance` and `prediction`. Follow remains running while maintaining distance; Pursue finishes when within arrival distance of the actual target. Flee uses the current threat position; Evade predicts the threat. Prediction uses native UCC, Rigidbody or NavMesh velocity.
- `Patrol`: `waypoints`, `speed`, `arrival`, `pause`, `random`; continuously traverses the supplied points. `Wander`: `speed`, `arrival`, `radius`, `pause`; bounded NavMesh sampling. `Search`: `candidates`, `distance`, `angle`, `mask`, `offset`, `hearingRadius`, `threshold`, `speed`, `arrival`, `radius`, `pause`; combines perception and wander and returns a detected entity.
- `WithinDistance`: `candidates`, `distance`, `lineOfSight`, `mask`; `CanSeeObject`: `candidates`, `distance`, `angle`, `mask`, `offset`; `CanHearObject`: `candidates`, `radius`, `threshold`. Each returns a detected entity or failure, clearing stale outputs. These use explicit lists of at most 128 active candidates; callers choose the candidates using game logic. Sight is 3D, uses a full FOV angle, and checks occlusion using the supplied included layer mask. The offset is applied equally to origin and target. Hearing is a simple playing AudioSource volume/distance estimate, not sampled sound intensity. There is no equivalent of all original tag/layer, bone, 2D and audio options yet.
- `Cover`: `threat`, `points`, `mask`, `speed`, `arrival`; choose a blocked line of sight from an available supplied point, reserve it, navigate there. Cover is not generated from arbitrary geometry. Reservation remains until reassigned, released, stopped or detached.
- `LeaderFollow`: `leader`, `speed`, `arrival`, `behind`; `Queue`: `leader`, `speed`, `arrival`, `index`, `spacing`; `Flock`: `neighbors`, `speed`, `arrival`, `radius`, `alignment`, `cohesion`, `separation`. Formation indices are one-based. These are per-agent tasks using game-provided lists and formation assignments rather than the original global group movement implementation.

Navigation requires an active native NavMeshAgent on a baked surface matching its agent type. UCC navigation uses the authored `NavMeshAgentMovement` ability, via the existing CharacterControl bridge. It does not write character transforms or tick a second movement simulator. An exclusive per-agent motion command prevents simultaneous behavior movement nodes from fighting each other. Existing paths/active scripted movement must be stopped before taking control; game scripts should not issue concurrent movement commands while a behavior owns movement. Repath requests are rate-limited; partial and invalid paths fail. Stop, cancellation and node completion release the command and restore modified agent speed/stopping distance/stopped settings. Native UCC animator and movement configuration determine actual speed and arrival; these are not guaranteed identical to NavMesh-only motion.

## UCC integration

All 18 source tasks have a `UCC/<name>` registration. The native `CharacterControl`, UCC health/attributes, inventory, item-set manager and item abilities implement the operations. `Damage`/`Heal` take `amount`; `GetAttributeValue` takes `name` and outputs a number; `GetItemIdentifierAmount` takes `itemId` and outputs an integer (authored collection item). `IsAlive`, `HasTakenDamage`, `IsAbilityActive`, `IsEffectActive` are conditions. Damage is recorded from the actual `OnHealthDamage` native event for attached behavior agents and consumed on query. `StartStopAbility` (`ability`, `start`) and `StartStopEffect` (`effect`, `start`) act on existing instances, not arbitrary CLR types. `SetAimTarget` takes `subject` (nil clears), `SetState` takes `state`, `active`. `StartEquipUnequip` takes `group`, `index` (`-1` unequip), `immediate`; `StartItemSetAbility` takes `ability`, `categoryId`. `StartStopInteract` takes `subject`, `start`; `StartStopUse` takes `slot`, `action`, `start`; `Reload` takes `slot`, `action`. `ExecuteEvent` accepts only `Horizen.`-prefixed game-defined native event names to avoid synthesizing native lifecycle and authority events. These request native actions and return acceptance, not completion of every animation or shot.

## Deathmatch AI

The original action/condition hierarchy is reflected in `Deathmatch/Actions/Attack/...`, `Deathmatch/Actions/Cover/...`, `Deathmatch/Actions/Team/...`, `Deathmatch/Actions/Utility/...`, `Deathmatch/Conditions/Attack/...`, and `Deathmatch/Conditions/Team/...`. The adapters support target search and switching, range and visibility, low health/ammo, tactical positioning, native weapon use and reload through UCC, cover selection/reservation, fallback, item and health pickup approach, grenade evasion and authored item use, leader selection, backup signals and V formation. No vendor DeathmatchAgent, TeamManager, CoverPoint or demo manager is attached. Game scripts own teams, resource classifications, target lists, spawn rules, scoring and match lifecycle.

- `Attack` and `TryThrowGrenade` request an existing native `Use` ability for `subject`, `slot`, `action`, `distance`, `angle`, `mask`, `offset`, `duration` (seconds, 0–60 exclusive of zero). The node checks visibility each update; it owns the started ability and restores the previous local look target when ending. This is an authored-action request, not synthetic projectile creation. `TryThrowGrenade` requires an authored grenade action selected by the game; it does not identify grenade types, automatically switch weapon, calculate a ballistic arc or assess explosive risk. `DetermineWeapon` outputs the equipped shootable slot with highest available ammunition for `action`; it does not score all inventory weapons by range/damage or equip a new weapon.
- `SearchForAmmo` and `SearchForHealth` navigate to the nearest supplied candidate, outputting the approached entity. World pickup consumption remains native/game-managed. `IsNearAmmo`, `IsNearGrenade`, `IsNearPowerAmmo`, `IsTargetNearExplosive` take explicit `subject`, `candidates`, `distance`; caller classifies resources. `ShouldFlee` is a health/ammo threshold policy, not the vendor tactical utility calculation.
- `FindCover` reserves a supplied occluded point and outputs its position; `CoverMovement` navigates, `StartCover` starts an explicitly named authored ability. Native cover stance generation from the kit is not included. `ReleaseCover` is an additional task. Cover is exclusive among Horizen agents and released on stop, detach and reset. It does not account for other non-Horizen occupancy.
- `RequestBackup` / `UpdateBackupRequest` send the string payload to supplied teammates' bounded signal inboxes; `ShouldProvideBackup` consumes a request and outputs the string. `FindLeader` chooses the nearest supplied live agent; `ShouldLeadSearch` checks the selected leader; `VFormation` uses explicit one-based formation slots. No global team manager or implicit team membership detection.
- `AddTargetToGameObjectSet` returns a new deduplicated entity list; `GetLastPosition` outputs the live subject position or supplied previous value; `Reset` clears the look target and reserved cover when no behavior motion/combat operation is owned. The complete vendor tactical memory/reset state machine is not replicated.

## Qualification

Run **Horizen > Setup Sample Game**, then run the full Unity EditMode and PlayMode suites including `StageSixteenRuntimeTests` and `StageSixteenBehaviorTests`. The updated default sample checks perception and native task scheduling on ordinary entities without requiring cloud access or additional assets. Tests also exercise native UCC health and damage events, movement cancellation, invalid schemas and a native NavMesh path. Actual Unity compilation, package API compatibility, NavMesh and UCC animation/combat execution, and IL2CPP are not verified in the delivery environment. Run scenarios with actual baked game geometry, authored weapons, inventory, cover and AI characters before using these tasks in gameplay. Previous Stage 15 gaps remain documented and have not been closed by this stage. Stage 17 adds custom Lua nodes and multiplayer AI.
