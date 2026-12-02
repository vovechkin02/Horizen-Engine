# Stage 12 — Networked character and gameplay replication

## Architecture and authority

Stage 12 adds an explicit `Network.Characters` Lua module, a prefab-authored `CharacterReplication` NetworkBehaviour, and a server-owned command adapter. It builds on Stage 10 NGO lifetime and Stage 11 Unity Multiplayer Services. It is not a replacement for the installed GreedyVox UCC integration. Native UCC remains authoritative for its own simulation, inventory, abilities, health, animator and equipment. The native monitors still carry their normal movement, animation, inventory, combat and respawn messages. Stage 12 adds a server-written **read-only observation channel** for Lua/HUDs and late-joining clients; it does not replay snapshots into the remote controller or spawn dynamic NetworkBehaviours.

Commands require a live registered root NetworkObject, a ready CharacterReplication, UCC multiplayer compile symbol, native NetCodeInfo authority, a listening Horizen-owned server/host and a **server-owned** object. The host's local server-owned player may execute supported non-movement commands; scripted movement is restricted to AI/Lua characters without the native player input handler. Remote-owned player characters can be spawned and queried, but cannot be mutated by this module. The older offline character/entity/physics/animation bindings retain their network mutation guards. There is no client-callable gameplay RPC in this stage. Clients cannot write the snapshot variables. No UGS player-ID/NGO-ID mapping is inferred.

Important: the inspected GreedyVox package (`Library/PackageCache/com.greedyvox.ucc3u6ngo@939d3f8124b6`) is owner-authoritative: `NetCodeInfo.HasAuthority()` is `IsOwner`. Its RPCs and custom transform messages require a separate security audit before use with untrusted clients. In particular, the inspected `NetCodeHealthAbstract.DamageRpc`, `DestoryRpc`, `NetCodeCharacter.AbilityActiveRpc`, item pickup/removal, transform synchronization and respawn RPCs do not establish complete sender/gameplay authorization merely by targeting a server or other peers. Stage 12's Lua guards do not fix vendor RPCs. Native combat against remote-owned targets, remote player authoritative input, ownership handoff, server-side hit validation and late-join restoration of all native state remain unqualified. Use trusted local peers for qualification; do not treat the implementation as production anti-cheat/security.

## Prefab preparation

1. Complete Stage 10 migration preparation and author a UCC network prefab with the existing required GreedyVox monitors, native inventory/health components and compatible animator/rig. Configure a GreedyVox NetCodeManager with NetworkSettings in the bootstrap scene as described in Stage 10. Do not add a second competing transform/animation replication component to a UCC character.
2. Copy the regular prefab into `Assets/Horizen` (do not edit a vendor prefab). Select it and run **Horizen > Networking > Prepare Selected Character Replication**. This appends `CharacterReplication` and, for AI characters lacking one, `ScriptMovementAbility` with manual start/stop. The tool does not add missing vendor monitors or create a full player rig. Alternatively author the component and ability manually before network registration. Configure all abilities/items/attributes identically on each peer. Keep the ability order and all NetworkBehaviour indices identical. Use a health-enabled NPC with a Respawner that stays spawned on death to qualify respawn.
3. Mark the prefab Addressable. Use the same build/content version and prefab hash on all peers. Do not change native ability arrays, item definition IDs or action/module layouts while connected. The existing `Network.registerPrefab` retains its lease for the session. Existing Stage 10 generic and native character prefabs without the new component remain valid for the old lifecycle API, but are not eligible for `Network.Characters` commands.

## Lua API

All functions use dot syntax. The first argument is a live network character handle (except `spawn` and `getAll`). IDs returned by `Network.getInfo` are canonical uint64 strings; item IDs are native uint32 numbers. Ability indices are **one-based within their native group**. Slots, action IDs and item-set group indices are zero-based. `true` for a native ability/equip/health request does not guarantee animation completion or a nonzero damage delta. Read the state after a later frame. There is no new client request channel; calls from a non-server are rejected.

| Function | Behavior |
| --- | --- |
| `Network.Characters.spawn(key[, options])` | Spawn a registered authored character; options match `Network.spawn`. |
| `getAll()` | Live network character handles with the replication component. |
| `canWrite(character)` | Whether the local runtime can invoke server-owned commands. |
| `getSnapshot(character)` | Read-only server-observed state (nil fields before initial sync). |
| `move(character,horizontal,forward[,worldSpace])`, `faceDirection(character,direction[,degreesPerSecond])`, `stop(character)` | Native scripted movement ability; requires authored AI movement ability and look source. |
| `moveTo(character,position)` | Native NavMeshAgentMovement, with baked NavMesh and initialized agent. |
| `teleport(character,position[,rotation])` | Native UCC position/rotation API. |
| `startAbility(character,index[,itemGroup])`, `stopAbility(...)` | Native authored ability index; no dynamic additions/reordering. |
| `pickup(character,itemId,amount[,slot[,forceEquip]])`, `remove(character,itemId,amount)` | Native collection-based quantity changes; capacity and slots checked. No runtime-local definitions or world drop. |
| `equip(character,itemId[,group[,immediate]])`, `unequip(...)` | Native valid item-set selection. |
| `use(character,slot,action)`, `stopUse(...)`, `reload(...)`, `aim(character,enabled)` | Native item ability requests; reject ambiguous wildcard actions. |
| `damage(character,amount)`, `heal(character,amount)` | Native health monitor path, not raw attribute writes. |
| `setAttribute(character,name,value)` | Native configured attribute, clamped; health and shield excluded. |
| `respawn(character[,position[,rotation]])` | Native Respawner for dead, still-spawned characters. |

```lua
await(Network.registerPrefab("guard", "network/prefabs/guard"))
await(Network.startHost({port = 7777}))
local guard = Network.Characters.spawn("guard", {position = Vector3.new(0, 1, 0)})
while not Network.Characters.canWrite(guard) do await(Time.nextFrame()) end
Network.Characters.move(guard, 0, 1)
Network.Characters.damage(guard, 10)
local state = Network.Characters.getSnapshot(guard)
if state.ready and not state.public.unavailable then Log.info(state.public.health) end
```

## Snapshot schema and events

The prefab contains two server-write NGO `NetworkVariable<FixedString4096Bytes>` fields. NGO initial state is delivered to late joiners. The server samples at most five times a second per object, only writes changed serialized values, and uses UTF-8 size limits (4090 bytes per field). The public snapshot carries health/shield, alive, movement/grounded state, server-observed transform/velocity, active movement type, perspective, model name, active normal/item abilities and equipped item IDs/slot/animator IDs. The owner/server snapshot adds nonzero inventory quantities, attribute values and ranges, and equipped shootable clip/reserve/reload data. This is observation only, not an anti-cheat guarantee or a private-storage guarantee against vendor messages. The native vendor protocol may itself expose some of this data. A server-owned NPC's private snapshot is intentionally unavailable to remote observers.

`getSnapshot` returns `{id, owner, serverOwned, ready, public?, private?}`. `public.unavailable` indicates a sampling failure; `overflow` signals a size/count limit. Public overflow retains vitals/pose and empties the ability/equipment arrays; private overflow empties its arrays rather than silently presenting a partial inventory. Snapshot values may lag native state, and intermediate state changes between samples may not appear. No exact event history is implied. The private field is omitted when unavailable or unauthorized. Do not use these snapshots as persistence records or client gameplay authority. The snapshot reads server-observed data for remote-owned players, not a guarantee that their simulation is server-authoritative.

`Events.on("network.characterStateChanged", function(snapshot) ... end)` uses the existing deferred global event bus on each peer. Initial snapshot and changes are emitted once per observed value; ordinary `network.spawned`, `network.despawned`, `network.ownershipChanged` events remain unchanged. Client/server disconnect and object despawn invalidate the existing entity handles. Sampling is driven by the active session poll so a dead/deactivated but still-spawned object can continue to report state. No Lua call is made from an NGO receive callback.

## Qualification

Re-run **Horizen > Setup Sample Game**. The default sample remains offline. Run `StageTwelveRuntimeTests` and the existing `StageTenNetworkTests` (now also checks that generic network objects cannot be used as characters). The explicit `StageTwelveCharacterTests` requires a configured GreedyVox scene and a prepared health-enabled AI prefab at `network/prefabs/stage12-character`; ensure spawn invincibility expires within two seconds and no automatic health regeneration masks the damage. It tests actual local-host native damage/heal/teleport and server snapshots, rejection of invalid calls and despawn. No external service is contacted.

For two-process late-join qualification, register the same fixture address in both builds. In a temporary qualification game's `Game.main` load `local q=await(Modules.load("network_stage12_qualification"))` and run `q.host("network/prefabs/stage12-character",18779)` on the first process or `q.client("network/prefabs/stage12-character",18779)` on the second. Set the qualification manifest startup timeout to at least 150 seconds (or run the qualification inside a game-owned scheduled task after main returns). Run client only after the host prints its ready message. Use an NPC starting with full health/shield, no regeneration and a nonzero maximum health, and an available UDP port. Compare the server snapshot and actual remote UCC health/equipment/animator state separately; the script checks late-join snapshot, permission denial and despawn, not all native replication. Do not run an independent cloud session simultaneously.

Additional required tests: host/dedicated with remote client movement, native projectile/impact validation, item pickup/drop and nonphysical stacks, item ability transitions, weapon reload and late join, shields, death and respawn, native transforms and animation, multi-peer disconnect, reconnect, transport interruption and IL2CPP. Use a real rig, authored item definitions and valid network settings. The archive does not contain a complete native network character fixture or modify vendor assets.

## Outstanding work

- Native server-owned commands are implemented, but full authoritative gameplay on remote-owned players and complete vendor native replication/late-join reconciliation are not complete. Public snapshot state is not applied to remote controllers. No dynamic networked character composition, arbitrary networked item definitions, full native world pickup/drop synchronization or effects/model/animation graph replication beyond the existing vendor monitors.
- Stage 10 project-wide Photon removal remains external. Vendor RPC hardening, connection approval and authenticated identity binding are required before public deployment. Stage 13 will add explicit Lua RPC/message/replicated variable and role-lifecycle infrastructure; it does not automatically make existing vendor RPCs secure.
- No Unity compiler or Editor was available in this environment. C# structural checks, Lua syntax and ZIP verification are not Unity execution. Native API baseline was inspected against the repository's UCC and GreedyVox source and NGO NetworkVariable documentation (https://docs.unity.cn/Packages/com.unity.netcode.gameobjects%402.13/manual/basics/networkvariable.html). Unity package compatibility, multi-peer tests and IL2CPP remain unverified.
