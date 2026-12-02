# Priority 1 — Character construction and configuration completion pass

Version 0.19.1 builds on Stage 19. Stage 20 has not begun. All changes are contained in Assets/Horizen. Native APIs were checked against the repository's UCC source, including CharacterBuilder, AbilityBuilder, Ragdoll, BossStomp, PlayAudioClip, Effect, Ability, Jump, AnimationEventTrigger and AudioClipSet. No vendor code or manifests are modified.

## Ragdolls

`Character.create` and CharacterTemplate definitions accept `ragdoll=true` (automatic humanoid skeleton) or a configuration table. Automatic generation requires a valid humanoid Avatar with the required hips, spine, head, upper/lower arms and upper/lower legs and endpoints. Generic rigs use explicit bone paths relative to the sole visual model. No separate first-person arms, pre-existing child rigidbodies, existing bone colliders/joints or nonuniform/mirrored scales are allowed. The factory validates the hierarchy before adding components. Generated bodies are kinematic, frozen and on UCC's SubCharacter layer until the native Ragdoll ability starts. Mass is distributed by weights; CharacterJoint swing and twist limits and capsule dimensions are configurable. The Ragdoll ability is added after bodies exist so its Awake can discover them. This is a conservative humanoid or explicit rig generator, not a recreation of Unity's editor Ragdoll Wizard. The factory does not regenerate an existing character's active physics hierarchy.

```lua
local npc = await(Character.create({
    model = "characters/guard-model",
    animator = "animation/guard-controller",
    controller = "ai",
    ragdoll = {mass = 75, radiusScale = 0.18, startOnDeath = true}
}))
```

An explicit rig:

```lua
local npc = await(Character.create({
    model = "prefabs/horizen-ragdoll-rig",
    health = false, standardAbilities = false,
    ragdoll = {startOnDeath = false, mass = 50, twistLimit = 25, swingLimit = 45, bones = {
        {path = "Hips", height = 0.3, radius = 0.08, weight = 2},
        {path = "Hips/Spine", parent = "Hips", height = 0.3, radius = 0.08, weight = 1}
    }}
}))
```

Bone `direction`: 0 X, 1 Y (default), 2 Z. `center` is a local Vector3. Omit parent on the sole root bone. Each other parent must be an ancestor included in the list. Bone paths must be unique. Mass 1–1000, radiusScale 0.05–0.45, twist/swing limits 0–90, up to 64 explicit bodies. Existing `character.ragdoll` methods operate the actual UCC ability. The installed vendor controls native death, respawn, delayed activation and simulation; generated body physics, collisions and respawn must be qualified with a real model. The current pass does not change vendor ragdoll internals.

## Construction recipes and reconfiguration

`firstPersonMovementType` and `thirdPersonMovementType` select the installed catalog movement aliases, validated against their actual perspective (defaults firstPersonCombat and thirdPersonAdventure). Both editor and runtime construction share the same definition. A missing third-person implementation is still an explicit error.

- `Character.getDefinition(character)` returns a JSON copy of the original construction recipe for a runtime-created/fromTemplate character. It does not capture subsequent property edits, items, combat state, or complete prefab metadata.
- `Character.createFromDefinition(json[,scope])` validates and asynchronously reconstructs a character; the recipe's explicit id must be unused. Omit/change its id in a separately authored recipe to create another instance.
- `await(Character.clone(character[,options[,scope]]))` creates a new independent character from the original recipe; options include id, name, position, rotation and active. The default pose/name/active state is copied from the source, and the new id is generated unless supplied. It loads its own asset leases. It does not duplicate acquired inventory, active abilities/effects or live configuration edits.
- `Character.reconfigure(character,options)` / `character:reconfigure(options)` validates all properties before mutation, preserves the entity identity, native inventory and controller, and attempts rollback on native setter failure. Requires a ready, active, engine-owned local character with all abilities/effects inactive. Supported fields: name, position, rotation, locomotion property table, abilities/effects/movementTypes arrays of `{type, occurrence?, properties}`. Lifecycle-changing properties and ability/index IDs are excluded from the bulk API; use their dedicated methods. Native callbacks already emitted by setters cannot necessarily be undone, so this is best-effort rollback, not a transactional native simulation.

```lua
npc:reconfigure({
    locomotion = {GravityAmount = 9.8, MotorDamping = 0.2},
    abilities = {{type = "Jump", properties = {Force = 5}}}
})
local clone = await(Character.clone(npc, {id = "guard-2"}))
```

## Effects, ability properties and animation

All three installed core effect names are now available for dynamic construction. `BossStomp` is a derived native effect that corrects the inspected UCC active-index initialization before the native stomp begins. It requires an attached native camera. `PlayAudioClip` is a derived native effect using the native AudioClipSet playback path, with explicit stop/update cleanup instead of an uncancellable delayed callback. It is created with Addressable audio assets; the per-effect scope releases clips on removal. Start explicitly; managed effects cannot be started concurrently through the bridge, because the vendor active array has known index issues. Authored vendor effects started internally can still bypass the bridge; do not rely on this as a global vendor fix.

```lua
local stomp = npc.effects:add("BossStomp", {
    RepeatCount = 3, RepeatDelay = 0.5,
    PositionalStrength = {min = 0.2, max = 0.5},
    RotationalStrength = {min = 1, max = 3}
})
local sound = await(npc.effects:addAudio({"audio/horizen-tone"}))
sound:start()
sound:stop()
npc.effects:remove(sound)
```

`Character.getTypes("effect")` identifies PlayAudioClip as requiring assets. Ragdoll/Jump/Fall/Generic and other supported abilities have expanded descriptors, including animation event timing (`{waitForAnimationEvent=false,duration=0.15}`), native range values, and ragdoll settings that are safe to expose. `await(ability:setAudioClips("start"|"stop"|"airborneJump",addresses))` installs the native AudioClipSet on an inactive ability (`airborneJump` requires Jump). Previously used clip leases are retained for the character lifetime to protect playing native sources. No arbitrary CLR fields/methods or arbitrary asset injection is exposed. Removal and reorder of inactive bridge-added abilities now work within the bridge-owned suffix, with native indices refreshed; authored/native dependency indices are not rewritten.

`await(character.animation:setClipOverrides({["OriginalClip"]="animation/replacement"}))` creates a private AnimatorOverrideController based on the current authored state machine; all original clip names must be unambiguous. Replaces the previous Horizen override map, retaining authored overrides not explicitly replaced. Does not replace UCC parameters or graph topology. `character.animation:resetClipOverrides()` restores the authored controller. Requires active owned local character, all abilities stopped, and compatible clips. Addressables leases and the generated controller are owned and released on reset/disposal. External controller replacement is detected and rejected. Actual state/monitor integration needs Unity qualification.

## Qualification

Re-run **Horizen > Setup Sample Game**. It generates and registers `prefabs/horizen-ragdoll-rig`, a minimal two-bone hierarchy, without touching existing assets. Run PriorityOneRuntimeTests and PriorityOneCharacterTests alongside the earlier Stage 5, 6, 8 and 9 tests. The PlayMode test checks native rigidbody/joint creation, separate cloned components, property validation and rollback-before-mutation, effect registration/removal, native index updates and stale-handle rejection. For further qualification, use a real humanoid model with correct UCC animation, and exercise native ragdoll start/death/respawn, joint limits, collisions, camera-attached stomp repetition/cancellation, native audio completion/cancellation, actual clip overrides with UCC parameters, non-default movement types, invalid prefab cleanup, and managed stripping/IL2CPP. No Unity compilation or execution was available during delivery.

## Remaining Priority 1 gaps

| Feature | Status |
|---|---|
| Dynamic explicit/humanoid ragdoll generation | Implemented, native execution unverified |
| Existing character reconfiguration | Expanded bounded in-place changes; structural replacement/controller conversion outstanding |
| Construction recipe copying | Implemented for factory-created characters; live snapshot and prefab extraction outstanding |
| Native movement type selection | Implemented for installed catalog |
| Runtime animator configuration | Authored graph clip overrides implemented; arbitrary AnimatorController state-machine generation is editor-only and not implemented |
| Native effect construction | All three core names supported; vendor effects' global active array still requires hardening |
| Native ability configuration | Expanded scalar/range/event/audio support; complex dependency graphs and arbitrary references outstanding |
| Safe removal and ordering | Bridge-owned inactive suffix; arbitrary authored/core changes remain restricted |
| Agility/Climbing | Existing installed catalog retained; complete add-on-specific setup outstanding |
| Lua-defined UCC abilities/effects/movement types | Outstanding (distinct from Stage 17 custom behavior nodes) |
| Full Character Manager editor parity | Partial; native editor graph authoring, structural reconfiguration and vendor-specific setup remain |
| Networked character construction | Priority 3, not implemented here |

This pass substantially addresses Priority 1, but does not assert complete UCC editor parity. Prior stages and their documented limits remain unchanged. Stage 20 remains outstanding.
