# Priority 5 — Tactical movement and Deathmatch AI completion pass

Version 0.19.5 extends the native Unity Behavior adapters from Stage 16. It retains all original task paths and their argument schemas. See `Stage16TaskCoverage.md` for the source-path inventory (68 concrete Movement Pack, UCC and Deathmatch AI tasks; two abstract bases). This pass does not introduce a Behavior Designer dependency or claim exact vendor behavior equivalence. All logic runs through the existing native Unity Behavior node scheduler and UCC command bridge.

## Match and team management

```lua
local scope = Resources.createScope("arena-match")
Deathmatch.configure({duration=300, scoreLimit=20, respawnDelay=5}, scope)
Deathmatch.join(redCharacter, "red")
Deathmatch.join(blueCharacter, "blue")
Deathmatch.addSpawn(redSpawnMarker, "red")
Deathmatch.addSpawn(blueSpawnMarker, "blue")
Deathmatch.registerResource(ammoPickup, "ammo")
Deathmatch.start()
local snapshot = Deathmatch.getStatus()
Log.info(snapshot.state)
```

One match per game VM. `configure(options[,scope])` requires a duration of 1–86400 real-time seconds and a score limit of 1–100000. `respawnDelay` is optional (-1 disables managed respawn; 0–600 seconds enables it). `join(entity,team)` accepts a live registered native Health participant, with at most 128 members and 32 distinct team names. `leave(entity)` unregisters one member. `addSpawn(entity,team)` registers an authored marker (team `*` denotes any team). `registerResource(entity,kind)`, `unregisterResource(entity)`, and `getResources(kind)` track classified live resources. `start`, `stop`, `close`, `getStatus`, `getEnemies(entity)` and `getTeammates(entity)` manage and query the match. State is `idle`, `configured`, `running`, or `finished`. Status contains `state`, `winner` (empty on tie), `remaining`, `scores` (team map) and `players` (entity, team, kills, deaths). Native `OnDeath` records enemy kills; suicide, friendly and unattributed deaths do not increment a team's score. The polling fallback counts an unattributed death when no native event arrives. Events `deathmatch.started`, `deathmatch.scoreChanged`, and `deathmatch.finished` are delivered through the deferred Lua event bus. Scope closure removes subscriptions and state, not the participants themselves. `stop` finishes scoring, but does not stop graphs or freeze gameplay; the game handles end-of-round transitions.

Managed respawn requires a native Respawner with its own automatic scheduling disabled. The manager excludes markers occupied by living roster members within 1.5 units, prefers the marker farthest from the nearest living enemy, then requests the native respawn. Markers must be authored on safe walkable ground. This is not a full capsule/geometry spawn validation system or a character prefab spawning system. It does not retry a native respawn that throws. Network matches are server-owned, using the existing server-role scope and `CharacterReplicationCommands.CanWrite`. Remote-owned characters cannot be enrolled; game code publishes score snapshots through existing network variables/RPCs if clients need them. Match state is not automatically replicated or migrated.

## Native tactical nodes

All leaf nodes use `{type=path,args={...},output="variable"}`. `Behavior.describeTask(path)` provides typed argument names and result types. The following additional task paths are implemented:

| Task | Arguments and result |
|---|---|
| Movement/DiscoverTargets | layers, tag (empty for any), enemiesOnly → entityList |
| Movement/AdvancedSight | candidates, layers, tag, distance, angle, mask, eye, bone, twoDimensional → entity |
| Movement/AdvancedHearing | candidates, radius, threshold, mask, occlusion → entity |
| Movement/EmitNoise | radius, duration |
| Movement/FindGeometryCover | threat, radius, spacing, mask → vector3 |
| Movement/GeometryCover | threat, radius, spacing, mask, speed, arrival |
| Deathmatch/Actions/Team/RememberTarget | subject, duration |
| Deathmatch/Actions/Team/RecallTarget | → entity |
| Deathmatch/Actions/Team/RecallPosition | → vector3 |
| Deathmatch/Actions/Team/FindResource | kind → entity |
| Deathmatch/Actions/Attack/SelectInventoryWeapon | subject, group, action, preferredRange, equipTimeout → integer slot |
| Deathmatch/Actions/Attack/SelectGrenade | same as SelectInventoryWeapon → integer slot |
| Deathmatch/Actions/Attack/ReloadEquipped | slot, action, timeout |
| Deathmatch/Actions/Attack/PreviewGrenade | subject, slot, action, duration, mask → vector3 |
| Deathmatch/Actions/Attack/ThrowGrenadeSafely | subject, slot, action, distance, angle, mask, offset, duration, flightTime, blastRadius, allies |
| Deathmatch/Actions/Attack/CollectResource | subject, distance |
| Deathmatch/Conditions/Attack/IsGrenadeSafe | subject, blastRadius, allies |

### Perception and cooperation

Advanced sight selects a registered enemy (or candidates supplied by the game), applies tag/layer filtering, local eye position, optional target-relative transform path or humanoid bone, field of view and physics occlusion. 2D sight uses XY coordinates, local right as facing, and Physics2D casts. Empty candidate lists use registered discovery. The legacy CanSeeObject also falls back to roster enemies and excludes known teammates. Hearing combines native AudioSource estimates and explicit, bounded noise stimuli (`Deathmatch.emitNoise(entity,radius,duration)`), with optional 3D occlusion. Stimuli expire in real time. This is not microphone or DSP analysis. Team memory stores the latest detected target and its last known position with an expiry, independent of individual blackboards.

Queue and VFormation accept index 0 for automatic membership ordering; positive indices retain the original explicit behavior. Queue membership is released when the owning node ends. Flock uses live roster teammates when its list is empty, with velocity-based alignment and separation. LeaderFollow applies separation steering to the desired destination. FindLeader and backup requests can use roster teammates, filtering explicitly supplied hostile teammates when membership is known. Native NavMesh/UCC remains responsible for movement and obstacle avoidance. There is no full vendor flock/queue coordinator, global role election or shared fixed-tick simulation.

### Cover

Geometry cover samples up to 36 points on the native NavMesh, checks occlusion from the threat at a crouched-height estimate, rejects conflicting reservations and incomplete paths, and chooses the shortest reachable candidate. The point reservation is held on successful navigation, released on node cancellation/failure or explicit ReleaseCover, reset or agent stop. Existing explicit cover objects share the spatial reservation registry. Cover is not a full polygon/edge analysis or automatically generated UCC cover stance. It requires a baked NavMesh; it does not provide continuous dynamic geometry revalidation or guaranteed physical occupancy exclusion.

### Combat and resources

Weapon selection enumerates up to 256 owned native identifiers and their already instantiated character items. It validates native item sets, scores ammunition, loaded rounds, use rate, configured simple damage and hitscan range, then requests native EquipUnequip and waits for the chosen slot. It does not instantiate unavailable equipment or derive exact DPS for arbitrary impact modules. ReloadEquipped waits for the native Reload ability and releases its owned command on cancellation. Compose selection, reload, movement and Attack nodes into game-specific combat policies. The original DetermineWeapon remains compatible with its equipped-only signature. TryThrowGrenade now requires a real throwable action.

Grenade preview uses only authored game projectile and thrower settings to estimate a path inside Unity. It performs bounded ray sampling and rejects the throw if the estimated endpoint is outside the intended target area or close to the actor or teammates. It does not modify throw velocity or create projectiles. ThrowGrenadeSafely invokes the existing native Use lifecycle after the check. The estimate assumes unit trigger force and unchanged motion, and does not simulate bounce, swept collider geometry, fuse timing, custom impact actions or actual detonation. It is not an exact guarantee; actual authored grenade behavior and friendly-fire policy must be qualified in Unity. SelectGrenade identifies authored throwable actions rather than specific grenade subtypes.

Resource classification is game-defined; SearchForAmmo and SearchForHealth use registered classifications when their candidate list is empty. CollectResource defers native pickup processing outside graph traversal, checks a live registered target, and reuses Priority 2's canonical offline pickup validation or Priority 3's server-owned stack-loot path. No shadow inventory quantity or synthetic damage is introduced. Health resources must be implemented by the game using native effects or item pickup behavior; this task does not synthesize healing.

## Validation and remaining parity

`PriorityFiveRuntimeTests` compiles each new node schema and verifies match configuration, rejection and scope closure. `PriorityFiveTacticalTests` uses real native UCC characters and native Unity Behavior nodes to exercise team-filtered sight, noise, target memory, resource discovery, scoring and match cleanup. The existing default sample also tests advanced perception/noise. Unity and a C# compiler are unavailable in the delivery environment; these tests are included but not run. Run the prior tests plus the new tests in Unity, then qualify geometry cover with baked levels, simultaneous queue/flock agents, weapon switching/reload, authored throwable assets, resource pickup and respawn in offline and server configurations. Inspect score/event behavior and network authority with multiple clients. No vendor assets or package manifests were modified.

Remaining gaps: exact original Movement Pack steering/perception/abort options, full shared formation and queue negotiation, complete tactical cover/stance and occupancy management, automatic game-specific weapon range and damage metadata, complete combat state machines and grenade trajectory/fuse risk modeling, complete Deathmatch AI Kit match/team/agent/spawn systems and demo parity, network score replication, host migration, native compile/runtime/IL2CPP qualification. These gaps are carried forward; Priority 5 is substantially expanded but not closed.
