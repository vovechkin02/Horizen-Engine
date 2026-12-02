# Stage 16 source task coverage

Source inventory from repository commit `3e71093811aadfde62387bc3ad0ce0365026dd20`. All concrete source names below have explicit registrations; adapted semantics and qualification limitations are recorded. This is a registration audit, not a claim of exact behavioral parity. The Deathmatch agent, shared-variable wrappers, cover/character components, team/game managers and demo scripts are not task entries and are outside this count. Stage 15 gaps remain separate.

## Movement (19 source entries)

| Source task | Lua type | Coverage / differences |
| --- | --- | --- |
| `CanHearObject` | `Movement/CanHearObject` | Partial: AudioSource distance/volume estimate; no 2D or sampled audio intensity. |
| `CanSeeObject` | `Movement/CanSeeObject` | Partial: explicit candidates and 3D LOS; no tag/layer discovery, bone targeting or 2D. |
| `Cover` | `Movement/Cover` | Partial: supplied cover points, occlusion and reservation, not geometry-derived cover. |
| `Evade` | `Movement/Evade` | Adapted: bounded native velocity prediction and nav destination. |
| `Flee` | `Movement/Flee` | Adapted: current threat position, no vendor lookahead settings. |
| `Flock` | `Movement/Flock` | Partial: per-agent alignment/cohesion/separation; no shared group manager. |
| `Follow` | `Movement/Follow` | Adapted: follows continuously, using native arrival distance. |
| `LeaderFollow` | `Movement/LeaderFollow` | Partial: maintains explicit leader offset; no vendor avoidance algorithm. |
| `MoveTowards` | `Movement/MoveTowards` | Adapted: plain transform or native UCC input; no all-purpose rigidbody movement. |
| `NavMeshGroupMovement` | Shared implementation | Abstract source base; per-agent formation and flocking tasks, no runnable registration. |
| `NavMeshMovement` | Shared implementation | Abstract source base; shared TacticalMotion implementation, no runnable registration. |
| `Patrol` | `Movement/Patrol` | Adapted: sequential/random waypoints and pause. |
| `Pursue` | `Movement/Pursue` | Adapted: bounded velocity prediction. |
| `Queue` | `Movement/Queue` | Partial: explicit formation index, not automatic queue negotiation. |
| `RotateTowards` | `Movement/RotateTowards` | Partial: look direction or native UCC yaw, no 2D/target Euler options. |
| `Search` | `Movement/Search` | Partial: bounded explicit-candidate sight/hearing and wander. |
| `Seek` | `Movement/Seek` | Adapted: destination vector supports blackboard linking; no direct target entity overload. |
| `Wander` | `Movement/Wander` | Adapted: bounded random NavMesh sampling, not original angular wander algorithm. |
| `WithinDistance` | `Movement/WithinDistance` | Partial: explicit candidates, optional 3D LOS. |

## UCC (18 source entries)

| Source task | Lua type | Coverage / differences |
| --- | --- | --- |
| `Damage` | `UCC/Damage` | Adapted: direct existing native UCC API; runtime qualification outstanding. |
| `ExecuteEvent` | `UCC/ExecuteEvent` | Partial: only game-defined Horizen. event names. |
| `GetAttributeValue` | `UCC/GetAttributeValue` | Adapted: direct existing native UCC API; runtime qualification outstanding. |
| `GetItemIdentifierAmount` | `UCC/GetItemIdentifierAmount` | Partial: authored collection IDs within signed int range. |
| `HasTakenDamage` | `UCC/HasTakenDamage` | Adapted: consumes buffered native damage event; requires attached agent. |
| `Heal` | `UCC/Heal` | Adapted: direct existing native UCC API; runtime qualification outstanding. |
| `IsAbilityActive` | `UCC/IsAbilityActive` | Adapted: direct existing native UCC API; runtime qualification outstanding. |
| `IsAlive` | `UCC/IsAlive` | Adapted: direct existing native UCC API; runtime qualification outstanding. |
| `IsEffectActive` | `UCC/IsEffectActive` | Adapted: direct existing native UCC API; runtime qualification outstanding. |
| `Reload` | `UCC/Reload` | Adapted: existing authored slot/action. |
| `SetAimTarget` | `UCC/SetAimTarget` | Adapted: direct existing native UCC API; runtime qualification outstanding. |
| `SetState` | `UCC/SetState` | Adapted: direct existing native UCC API; runtime qualification outstanding. |
| `StartEquipUnequip` | `UCC/StartEquipUnequip` | Adapted: zero-based group/index, checks validity. |
| `StartItemSetAbility` | `UCC/StartItemSetAbility` | Adapted: named existing ability plus category ID. |
| `StartStopAbility` | `UCC/StartStopAbility` | Adapted: direct existing native UCC API; runtime qualification outstanding. |
| `StartStopEffect` | `UCC/StartStopEffect` | Adapted: direct existing native UCC API; runtime qualification outstanding. |
| `StartStopInteract` | `UCC/StartStopInteract` | Adapted: direct existing native UCC API; runtime qualification outstanding. |
| `StartStopUse` | `UCC/StartStopUse` | Adapted: existing authored slot/action. |

## Deathmatch (33 source entries)

| Source task | Lua type | Coverage / differences |
| --- | --- | --- |
| `Actions/Attack/Attack` | `Deathmatch/Actions/Attack/Attack` | Partial: timed authored Use with LOS checks; no complete vendor weapon/attack state machine. |
| `Actions/Attack/AttackMovement` | `Deathmatch/Actions/Attack/AttackMovement` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Actions/Attack/CheckForTargetSwitch` | `Deathmatch/Actions/Attack/CheckForTargetSwitch` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Actions/Attack/CheckForUpdatedTarget` | `Deathmatch/Actions/Attack/CheckForUpdatedTarget` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Actions/Attack/DetermineWeapon` | `Deathmatch/Actions/Attack/DetermineWeapon` | Partial: choose equipped slot by ammunition, not full inventory weapon scoring/equipping. |
| `Actions/Attack/EvadeGrenade` | `Deathmatch/Actions/Attack/EvadeGrenade` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Actions/Attack/Flee` | `Deathmatch/Actions/Attack/Flee` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Actions/Attack/SearchForAmmo` | `Deathmatch/Actions/Attack/SearchForAmmo` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Actions/Attack/SearchForHealth` | `Deathmatch/Actions/Attack/SearchForHealth` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Actions/Attack/SearchForTarget` | `Deathmatch/Actions/Attack/SearchForTarget` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Actions/Attack/SpeedChangeMovement` | `Deathmatch/Actions/Attack/SpeedChangeMovement` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Actions/Attack/TryThrowGrenade` | `Deathmatch/Actions/Attack/TryThrowGrenade` | Partial: authored Use action; no grenade identification, ballistic solver, auto-equip or risk assessment. |
| `Actions/Cover/CoverMovement` | `Deathmatch/Actions/Cover/CoverMovement` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Actions/Cover/FindCover` | `Deathmatch/Actions/Cover/FindCover` | Partial: explicit occluded points and Horizen reservations, not vendor CoverPoint manager. |
| `Actions/Cover/StartCover` | `Deathmatch/Actions/Cover/StartCover` | Partial: named authored ability only; vendor cover stance not recreated. |
| `Actions/Team/FindLeader` | `Deathmatch/Actions/Team/FindLeader` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Actions/Team/RequestBackup` | `Deathmatch/Actions/Team/RequestBackup` | Partial: bounded string signals to supplied teammates. |
| `Actions/Team/UpdateBackupRequest` | `Deathmatch/Actions/Team/UpdateBackupRequest` | Partial: emits updated string signal, no global backup request registry. |
| `Actions/Team/VFormation` | `Deathmatch/Actions/Team/VFormation` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Actions/Utility/AddTargetToGameObjectSet` | `Deathmatch/Actions/Utility/AddTargetToGameObjectSet` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Actions/Utility/GetLastPosition` | `Deathmatch/Actions/Utility/GetLastPosition` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Actions/Utility/Reset` | `Deathmatch/Actions/Utility/Reset` | Partial: clear aim/cover state, not full vendor state machine. |
| `Conditions/Attack/IsAmmoLow` | `Deathmatch/Conditions/Attack/IsAmmoLow` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Conditions/Attack/IsHealthLow` | `Deathmatch/Conditions/Attack/IsHealthLow` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Conditions/Attack/IsNearAmmo` | `Deathmatch/Conditions/Attack/IsNearAmmo` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Conditions/Attack/IsNearGrenade` | `Deathmatch/Conditions/Attack/IsNearGrenade` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Conditions/Attack/IsNearPowerAmmo` | `Deathmatch/Conditions/Attack/IsNearPowerAmmo` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Conditions/Attack/IsTargetInSight` | `Deathmatch/Conditions/Attack/IsTargetInSight` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Conditions/Attack/IsTargetNearExplosive` | `Deathmatch/Conditions/Attack/IsTargetNearExplosive` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Conditions/Attack/IsTargetWithinDistance` | `Deathmatch/Conditions/Attack/IsTargetWithinDistance` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Conditions/Attack/ShouldFlee` | `Deathmatch/Conditions/Attack/ShouldFlee` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Conditions/Team/ShouldLeadSearch` | `Deathmatch/Conditions/Team/ShouldLeadSearch` | Partial: adapted to explicit game-owned candidates or native character configuration; not full vendor manager semantics. |
| `Conditions/Team/ShouldProvideBackup` | `Deathmatch/Conditions/Team/ShouldProvideBackup` | Partial: consumes buffered request; game decides policy. |

Additional task: `Deathmatch/Actions/Cover/ReleaseCover`.

Total source entries: 70; concrete mapped: 68; abstract bases: 2. Registered new paths: 69. All entries still require Unity compile and behavioral qualification.
