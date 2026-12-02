# Completion pass 2 — Priority 2: Character construction and configuration

Version 0.19.12. The uploaded 0.19.11 archive is the baseline. This pass extends the native character builder rather than replacing UCC. No external packages, assembly references or vendor assets are modified. All prior APIs and asset GUIDs are retained. The implementation remains offline-only for new recipes and custom capabilities; network reconstruction belongs to the subsequent multiplayer priorities.

## Portable recipes

A schema-1 recipe is plain Lua data accepted by the existing `Data` and `Save` APIs. It contains exactly one source: `definition` (the JSON representation of the generated CharacterDefinition, maximum 65,536 UTF-8 bytes), or `prefab` (the Addressable address of a complete authored local UCC prefab). The original `Character.create`, `fromTemplate`, `spawn`, `getDefinition`, and `clone` retain their existing semantics. `makeRecipe` uses the existing character definition parser. `makePrefabRecipe` does not load an asset; the complete prefab and network hierarchy are validated when instantiated. `validateRecipe` validates the portable schema, supported native addition types and properties, custom parameters and ordering; actual prefab dependencies and patch target membership require native construction.

```lua
local recipe = Character.makeRecipe({
    controller = "ai", health = false, standardAbilities = false,
    perspective = "firstPerson"
})
recipe.spawn = {id = "guard", name = "Guard"}
recipe.nativeAbilities = {{type = "Generic", properties = {StartType = "Manual", StopType = "Manual"}}}
recipe.customAbilities = {{name = "Lua/Charge", duration = 0.5, allowPosition = false}}
recipe.customEffects = {{name = "Lua/Flash", duration = 0.2}}
recipe.customMovementTypes = {{name = "Lua/Walk", firstPerson = true, inputScale = 0.5, facing = "fixed"}}
recipe.activeMovement = "Lua/Walk"
recipe.configuration = {locomotion = {GravityAmount = 8}}
assert(Character.validateRecipe(recipe))
local character = await(Character.createRecipe(recipe, owner))
```

`spawn` optionally overrides id/name/position/rotation/active. `nativeAbilities`, `nativeEffects`, `nativeMovementTypes` are arrays of `{type, properties?}` (up to 32 each; movement properties go in `configuration.movementTypes`). These use the existing allowlisted native construction and dependency validation. Addressable audio effects require the existing explicit `effects:addAudio`, not the recipe addition list. `customAbilities`, `customEffects` and `customMovementTypes` use the definitions below, up to 32, 32 and 2 respectively. `installOrder` optionally provides a dense list of `{group,index}` references to each addition exactly once, with one-based indices; without it native additions precede custom additions. An exported recipe includes actual relative order of portable installed additions. `activeMovement` optionally selects an installed native or custom movement type.

`configuration` accepts the scalar groups `locomotion`, `abilities`, `effects`, `movementTypes` from `Character.reconfigure`, excluding placement (use spawn) and lifecycle properties. For configuration the reconstruction operation temporarily activates the character and waits up to ten scheduler-real-time seconds for initialization and, when a scalar patch is supplied, for abilities and effects to become idle. It then installs the additions in order, applies the patch and selected movement, restores the intended active state and publishes the character-created event. A failed or cancelled candidate is destroyed through entity lifetime cleanup. Character registry lookup/listing excludes pending recipe candidates. The native GameObject and ordinary entity registry can exist during initialization; this is not a fully isolated transaction against arbitrary native callbacks. UCC's initializers and authored scripts may have side effects. Do not load untrusted prefabs or Lua modules.

## Inspect, capture and export

```lua
local info = Character.inspectConfiguration(character)
local captured = Character.captureConfiguration(character, {
    locomotion = {"GravityAmount"},
    abilities = {{type = "Generic", occurrence = 1, properties = {"AllowPositionalInput"}}}
})
local copyRecipe = Character.exportRecipe(character, {locomotion = {"GravityAmount"}})
copyRecipe.spawn.id = "guard-copy"
local copy = await(Character.createRecipe(Data.decode(Data.encode(copyRecipe)), owner))
```

Inspection reports controller, source kind, root component type names, active movement, installed ability/effect/movement types and occurrences, allowlisted property descriptors, and whether export is possible. `hasNonportableAudioEffects` identifies a known omitted dynamic audio effect. Capture reads only explicitly selected round-trippable properties, up to 256, and rejects custom capability or lifecycle fields. It returns a scalar patch without mutating the character. Export uses the known original construction source, live placement/activation, installed native additions (original options), custom definitions and installation order. A provided selection replaces the saved scalar patch; without it the previously applied recipe patch is carried forward. It deliberately omits the character ID. It does not infer arbitrary asset addresses, capture every native field, export changes made by arbitrary native scripts, or save runtime health/inventory/equipment, ability activation, state presets, animator overrides, audio leases, camera possession or physics state. Changes to native options after installation require explicit capture of supported properties. Dynamic custom enabled state is not persisted. An attached scene object without a known source address can be inspected, but cannot be exported automatically. Prefab-spawned records retain their source address; authored prefab configuration is reproduced by referencing the prefab, not decompiling its serialized contents. `Character.getTypes` now includes native type names, declared RequireComponent dependencies and inventory requirements; this is not a complete add-on dependency solver.

## Structural rebuilding and controller conversion

```lua
local replacement = await(Character.convertController(character, {
    controller = "player", input = "input/horizen-sample",
    id = "player", name = "Player"
}, owner))
-- The original is unchanged; the game decides when to release it and possess the replacement.
```

`Character.rebuild(character, recipe[,scope])` creates a new independent candidate from a supplied recipe, defaulting missing placement/name/activation to the source. `convertController(character,{controller,input?,navigation?,id?,name?,active?,selection?}[,scope])` exports a generated character and changes its controller construction definition; player input is required, navigation is disabled by default for players, and explicit incompatible values are rejected. AI/Lua conversion uses the existing native builder and player conversion uses independently cloned InputActionAssets. Player input remains detached until the normal camera/possession flow attaches it. Both operations preserve the original character and identity; no destructive in-place conversion, transparent handle retargeting, state transfer or automatic possession is attempted. Native vendor controller-conversion helpers destroy existing components immediately and are not used for live conversion. Complete prefab sources require a separate authored replacement recipe to change controller structure.

In the editor, select a CharacterTemplate or an Addressable complete local UCC prefab and use **Horizen > Characters > Export Selected Character Recipe**. It exports a Lua module returning schema-1 data. A prefab must already be registered as Addressable; no package or asset registrations are changed. Register the exported module using normal Lua Addressables workflows. This preserves authored structures by reference and does not extract a complete editable CharacterDefinition from arbitrary prefab internals.

## Native Lua-configured capabilities

The new native subclasses `LuaAbility`, `LuaEffect`, and `LuaFirstPersonMovement` / `LuaThirdPersonMovement` accept a portable declarative Lua configuration. They are actual native UCC types, initialized through the existing native setters, and never execute Lua synchronously in physics, Animator, or effect callbacks. They are installed on initialized engine-owned local characters. Names must start with `Lua/` and be unique on the character. Use normal character events for game-defined Lua reactions.

```lua
local charge = character.abilities:addCustom({
    name = "Lua/Charge", duration = 0.5,
    concurrent = true, allowPosition = false, allowRotation = true,
    animatorIndex = 2, animatorInt = 1, animatorFloat = 0.5
})
character:on("abilityStarted", function(event)
    if event.type == "Lua/Charge" then Log.info("Charge started") end
end)
charge:start()
```

Ability fields: `name`, `duration` (0 means explicit stop, otherwise up to 3600 scaled Unity seconds), `concurrent`, `allowPosition`, `allowRotation`, `animatorIndex` (-1 to 4096), `animatorInt`, `animatorFloat`. Manual start/stop only; UCC native start/stop checks and configured Animator parameters still apply. Effect fields: `name`, `duration`. Effects provide native start/stop state and deferred events; visuals/audio/gameplay reactions are authored through Lua event handlers. Movement fields: `name`, `firstPerson`, `inputScale` (0–1), `turnLimit` (0–180 degrees per native invocation), `facing` (`camera` uses incoming camera horizontal delta, `input` uses local input yaw, `fixed` returns zero yaw). One custom movement per supported perspective because UCC indexes movement types by CLR type name. Custom parameters are immutable; use remove/recreate, with standard ability/effect suffix and inactive movement removal restrictions. `getCustomDefinition()` returns detached portable parameters for a custom handle. Timed stop and session-admission cleanup run through CharacterControl polling outside native simulation traversal; native custom start/input also checks offline authority. This is deliberately a bounded declarative extension, not arbitrary Lua implementations of every UCC virtual method. Existing Lua behavior nodes can orchestrate native ability starts and events but cannot allocate custom capabilities in unrelated scopes.

## Verification and limitations

Included `CompletionTwoPriorityTwoTests` (portable schemas, rejection cases, manifest compatibility) and `CompletionTwoPriorityTwoCharacterTests` (native recipe roundtrip, custom ability/effect lifecycle, active movement, failed reconstruction cleanup, controller conversion). Run the existing Setup Sample Game command and rebuild Addressables; explicitly run the player-input fixture test and earlier character construction, control and inventory suites. Validate the optional Agility/Climbing add-ons with real authored Animator and dependency fixtures. Unity compilation, Test Runner, native serialization and IL2CPP have not been executed in the packaging environment. Static structure, Lua syntax, metadata preservation and the API index are checked.

Still outstanding: complete extraction of arbitrary authored prefabs into editable definitions; in-place controller/structural conversion retaining identity; live stateful character cloning; arbitrary Lua-native simulation callbacks and custom movement algorithms; complete optional Agility/Climbing dependencies; unrestricted authored ability removal/reordering; runtime authoring of Animator Controller state machines. Item and combat recipe/state parity, network reconstruction and complete world persistence remain later priorities. Stage 20 has not commenced.
