# Completion pass 3 — Priority 2: live native character authoring

Engine 0.19.22. Baseline: uploaded 0.19.21 Priority 1 archive. Only `Assets/Horizen` changes. Existing engine APIs, schema-1 recipes, asset metadata and previous engine-version manifests remain supported.

## Live configuration export

`Character.exportRecipe(character[,selection])` now refreshes successful bridge configuration edits from the actual installed native objects. Edits made through `Character.reconfigure`, `locomotion:setProperty`, `setGravity`, `setCollisionEnabled`, `setRootMotionEnabled`, `setSpeedMultiplier` and native capability `setProperty` are tracked by instance and resolved to their current type/occurrence at export. Original portable addition properties are also refreshed. Removed capabilities no longer contribute their stale configuration. An explicit selection continues to replace the implicit configuration selection. Lifecycle-only setters are not applied through the configuration table. Native enabled states are preserved separately by live checkpoints.

`Character.inspectNativeValues(character)` returns a detached `{configuration,captured,omissions,omitted}` report of currently readable, round-trippable allowlisted native property values. It checks types and values through the same conversion rules used by the native property setter, skips lifecycle-only or invalid values, and records up to 256 omission details. It captures at most 256 properties. No setters are invoked. This is an inspection and explicit authoring aid, not arbitrary CLR serialization or a guarantee that every setter is valid on a different prefab. Use the report as a starting point, then review it before assigning `recipe.configuration`.

```lua
actor:setGravity(8)
actor.locomotion:setProperty('MotorRotationSpeed', 12)
local recipe = Character.exportRecipe(actor)
assert(recipe.configuration.locomotion.GravityAmount == 8)
local report = Character.inspectNativeValues(actor)
```

`Character.exportAuthoredRecipe(character,address[,selection])` exports an attached character against an explicitly chosen Addressable prefab, plus portable live configuration and bridge additions. This does not infer or prove the source asset address, or reconstruct the complete native authored hierarchy. Use a matching authored prefab with the same baseline capabilities; `Character.inspectConfiguration` reports nonportable audio and presentation edits. Existing `exportRecipe` remains the correct path for known generated or Addressable-spawned sources.

## Live character snapshots

```lua
local snapshot = Character.captureState(actor)
assert(Character.validateState(snapshot))
Save.write('character-state',snapshot,1)
local copy = await(Character.restoreState(snapshot,{
    id='copy',position=Vector3.new(10,0,0)
},owner))
```

`captureState(character[,selection])` captures a detached schema-1 character state envelope, separate from the original construction recipe schema. It includes:

- The current portable recipe, root placement, scale, layer and Rigidbody mass.
- Native character attribute values/bounds and supported auto-update configuration; the current timer phase is not captured.
- Native health/shield attribute mapping, invincibility, fall damage configuration and respawn settings.
- Ordered native ability/effect/movement-type rosters and enabled flags; active movement type.
- Available model names and selected model index.
- Supported generated item definitions, item-local state, magazine counts, reserve stacks and native active equipment sets, using the existing world-archive inventory adapter.

Capture requires an initialized, independent, active, idle, living and engine-owned offline character. Stop movement and all active abilities/effects first. Known runtime audio/material/attachment/clip override edits and attached Lua scripts are rejected rather than silently discarded. Use `WorldArchive` for component/behavior references. The adapter does not capture arbitrary native component changes, native animation playback, runtime state presets, camera/input assignments, active abilities, dead/ragdoll state, suspended tasks or graph execution. Default recipe export reflects tracked native edits, not every arbitrary external change. Explicit `selection` can capture additional portable property values. The state remains subject to the existing 1 MiB codec limit and inventory limits.

`restoreState(snapshot[,placement[,scope]])` and `cloneLive(character[,placement[,scope]])` create a fresh active character, preserving the original. Placement accepts `id`, `name`, `position`, `rotation`. A missing ID generates a fresh identity; supplying a used ID fails. Exact native capability order, model roster, attribute and inventory compatibility are checked. Items are reconstructed and verified through the existing archive adapter. The candidate stays hidden from ordinary Lua discovery until commit; on failure/cancellation the operation disposes pending work and destroys the candidate. The source is not locked or mutated by snapshot/clone, and changes after capture are not mirrored. Native Awake/OnEnable, physics and vendor side effects are not globally transactional; choose nonoverlapping placement. Deadline: 60 seconds. The older `Character.clone` remains construction-only for compatibility.

## Structural recipe editing and state-preserving rebuild

```lua
local recipe = Character.editRecipe(Character.exportRecipe(actor), {
    clear={'customAbilities'},
    customEffects={{name='Lua/Flash',duration=0.2}}
})
local replacement = await(Character.rebuildLive(actor,recipe,{
    id='replacement',capabilities='matching',position=Vector3.new(20,0,0)
},owner))
```

`editRecipe(recipe,patch)` returns an independent validated recipe. Supports replacing a full generated `definition` using Character.create option syntax, `spawn`, `configuration`, native/custom capability lists, `activeMovement` and `installOrder`, and explicitly clearing optional fields with `clear`. It cannot replace the source kind or clear the source/schema. Changed addition groups discard stale install-order references unless a complete new order is supplied. Generated `definition` replacement is a full replacement, not a recursive patch. Asset/native compatibility is checked during actual candidate construction. Explicitly clear configuration entries that refer to removed capabilities.

`rebuildLive(character,recipe[,policy[,scope]])` applies a different validated structure and restores supported state. Exact preservation is the default. For a deliberate structural change:

| Policy | Semantics |
|---|---|
| `capabilities='exact'` | Require identical ordered rosters and restore enablement/active movement. |
| `capabilities='matching'` | Match each source capability by native type/name and occurrence, restore enablement for matches, leave new capabilities at defaults. Missing old capabilities are allowed. |
| `capabilities='reset'` | Keep the replacement recipe's native capability state. |
| `preserveInventory=false` | Explicitly keep the new native inventory defaults instead of restoring the saved loadout. |
| `preserveAttributes=false` | Explicitly keep the replacement's health/attribute/respawn defaults. |
| `preserveModel=false` | Explicitly keep the replacement's model selection. |

The three preservation flags default to true. `restoreState` and `cloneLive` do not allow dropping state. `rebuildLive` still preserves root mass/layer/scale and captured placement unless overridden by recipe/options. The replacement is returned with a new entity handle; the original remains live and untouched. Destroy it only after the game has transferred its own references and possession. Full native topology mutation of an already initialized UCC root remains unsafe without specific native initialization/destruction adapters.

`convertControllerLive(character,options[,scope])` changes a generated AI/Lua/player structure by rebuilding with the current recipe and restoring the compatible idle state. Uses `controller`, `input`, `navigation`, `id`, `name`, `active`, `selection` as in the existing conversion API, but the target must be active. Uses matching capability mode because native controller structure can differ. Requires a compatible inventory/attribute/model roster. New player input/camera pairing remains a game-controlled step. Original character stays intact. The original `convertController` remains a construction-only API.

## In-place AI/Lua handoff

```lua
assert(Character.setControllerMode(actor,'lua'))
assert(actor:getController()=='lua')
```

Changes an existing generated AI/Lua actor's logical controller designation without changing its native root or inventory. Requires global lifecycle permission, owned offline native actor, initialized and alive, no unrelated active capabilities. Detaches the previous managed behavior graph, stops script movement and native navigation, then changes the role and stored construction definition. The caller can attach a new graph when desired. A failed native stop leaves the role unchanged but does not restore an already detached graph. Player structure changes are rejected: the native UCC input/look-source lifecycle differs. Use `convertControllerLive` for a player/AI structural replacement.

## Capability installation diagnostics and declarative behavior

`character.abilities:inspectInstallation(name[,properties])` reports `canInstall`, `nativeType` and `reasons` using the same supported-type, dependency, inventory, NavMesh, duplication and capacity checks used by native installation. Also reports readiness, ownership and multiplayer constraints. Installed vendor types are still resolved through the explicit catalog; no arbitrary CLR type names or automatic dependency installation. Agility/Climbing entries require the installed native add-on assembly, compatible character/animator and any required components; inspect does not certify every vendor-specific asset prerequisite.

```lua
local ability = actor.abilities:addCustom({
    name='Lua/Charge',gate=false,grounded='grounded',minimumSpeed=1,
    stopWhenConditionLost=true,duration=3
})
ability:setGate(true)
if ability:conditionsMet() then ability:start() end
```

Custom native manual abilities now support portable `gate` (default true), grounded condition (`any`, `grounded`, `airborne`), minimum velocity magnitude, and optional stop when conditions become false. `setGate`, `getGate`, and `conditionsMet` expose the explicit gate state; native `CanStartAbility` validates the conditions and normal UCC checks. The engine polls active custom abilities for condition loss and duration outside native simulation traversal. No synchronous Lua callback is executed from a native ability/physics callback. `gate` is serialized in the custom capability recipe. This is a declarative native adapter, not arbitrary Lua ability code execution.

```lua
local movement = actor.movementTypes:addCustom({
    name='Lua/RotatedInput',firstPerson=true,inputScale=0.8,
    deadzone=0.15,inputRotation=90,horizontalScale=-1,forwardScale=1,
    facing='input',turnLimit=90
})
actor.movementTypes:set(movement)
```

Custom movement now supports radial deadzone, per-axis signed scaling and planar input rotation, with clamping and the original facing/yaw controls. Defaults preserve earlier behavior. These settings are fully portable. Arbitrary synchronous movement algorithms, vendor movement subclasses and native Animator Controller authoring remain outside this adapter.

## Editor authoring

CharacterTemplate inspector now supports validated construction-definition JSON export/import. Import validates the definition, native perspective types and explicitly registered Addressable asset types before recording an Undo action and replacing the template definition. Existing recipe export and template scene construction remain available. No vendor editor scripts or project files are changed. This is not a complete visual UCC Character Manager clone.

## Qualification

Run `CompletionThreePriorityTwoTests` and `CompletionThreePriorityTwoCharacterTests` together with earlier Character, Inventory, WorldArchive, Behavior and multiplayer recipe regression suites. The explicit controller/loadout fixture requires **Horizen > Setup Sample Game** and rebuilt Addressables. Verify idle generated and authored source variants, native item-set convergence, capability order/enablement, failed construction cleanup, current configuration export after removal/reorder, custom activation gate/duration, and AI/Lua handoff while an AI graph is running. Four new Unity tests are provided. Only static source/package checks were run here; Unity compilation, native runtime and Test Runner are unavailable.

Remaining: arbitrary authored-prefab structural extraction, in-place native player/AI conversion, arbitrary core ability removal/reordering, full Agility/Climbing vendor prerequisite coverage, complete live authored equipment, active native state and presentation override cloning, full Lua-authored native capability algorithms, complete camera/Animator Controller construction and visual authoring. Priority 2 is expanded but still partial against complete UCC Character Manager parity.
