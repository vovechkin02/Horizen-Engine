# Priority 9 — Persistence, localization and development tooling (0.19.9)

Baseline: Horizen Engine 0.19.8 — Priority 8. All source changes are confined to `Assets/Horizen`. Existing asset GUIDs and manifest compatibility are preserved.

## World checkpoints

`WorldState.track(key, entity)` registers an existing local scene root under a stable, game-defined identifier (the same lowercase identifier format as save slots). Register at most 256 roots. `WorldState.untrack(key)` removes a registration. `WorldState.capture()` returns portable schema-1 data containing the scene identity, local position, normalized rotation, scale and activation of all currently live registered roots. `WorldState.restore(checkpoint)` validates the complete roster, scene identities and transforms before applying changes. On a native mutation failure it attempts reverse-order rollback; arbitrary native lifecycle callbacks can make rollback incomplete. It rejects network sessions, network hierarchies, characters, rigidbody hierarchies and non-root objects. Destroyed registrations are pruned on the next registry operation.

```lua
local entity = Entity.create({name="Crate", position=Vector3.new(1,2,3)})
WorldState.track("warehouse-crate", entity)
WorldState.save("warehouse")
entity:setPosition(Vector3.new(4,5,6))
assert(WorldState.load("warehouse"))
WorldState.untrack("warehouse-crate")
```

`WorldState.save(slot)` writes through the existing Save store. `WorldState.load(slot[, backup])` returns false for a missing slot and otherwise restores the complete validated roster. For a new VM, load the appropriate scene and reconstruct/re-register entities under the same stable keys before restoration. This is opt-in transform and activation persistence, not a Unity scene serialization system. The game must explicitly reconstruct prefabs, scene hierarchy, character inventories, physics, gameplay state and network identities. Existing `Save.capture` / `Save.restore` remain available for those data. Do not use the same save slot for different formats.

## Cooperative storage writers

Each record category uses a persistent `.writer.lock` file opened with `FileShare.None` while a cooperating writer updates or deletes records. Nested operations on the same store reuse the lock. Storage set/remove, Behavior Designer preferences set/delete and backup restoration hold the lock across read-modify-write. A competing process should fail rather than overwrite another writer's update. The lock file is not deleted and is not a record. Existing checksums, atomic replacement and backup recovery remain intact. File sharing and rename guarantees depend on the runtime/filesystem; this is not a distributed database and does not protect against noncooperating processes. Qualify inter-process contention on the target desktop platform.

## Settings and input profiles

`input:exportProfileData()` returns the schema, action/binding-layout fingerprint and native override JSON. `input:importProfileData(data)` rejects layout mismatches, in-progress rebinding and oversized payloads and attempts to restore the previous override JSON if native loading throws. `Settings.validate(values)` validates a settings table and returns normalized values without committing them. Settings bundles store settings and one compatible input context in one checksummed record, separate from existing settings and input-only profiles.

```lua
local input = await(Input.load("input/player"))
Settings.define({schema=1,values={masterVolume={type="number",default=1,min=0,max=1}}})
Settings.saveBundle("player", input)
assert(Settings.loadBundle("player", input))
Settings.applyPresentation()
```

`Settings.readBundle(name[, backup])`, `Settings.listBundles()`, `Settings.deleteBundle(name)`, and `Settings.restoreBundleBackup(name)` manage these records. `Settings.writeBundle(name, profileData)` is a lower-level record writer. Bundle loading validates settings before importing bindings, then commits settings. It does not apply presentation automatically, pair physical devices, or create action maps. Persisted overrides must match the action/binding GUID layout, including any composites.

`Settings.applyPresentation()` now captures synchronous native baselines and attempts reverse-order rollback on failure. Quality-level selection and quality overrides are applied separately so the selected quality level's previous settings can be restored too. Locale events and native side effects cannot be made globally atomic; display resolution requests are issued last because actual mode changes are asynchronous. Hardware acceptance is not certified, and rollback failure is reported explicitly.

## Localization

`Localization.pluralCategory(count[, locale[, ordinal]])` exposes the cardinal or ordinal category. Counts may be ordinary finite Lua numbers or invariant decimal strings with up to 12 fractional digits. Decimal strings retain visible trailing zero operands (e.g. `"1.0"`), which Lua numbers cannot. Numeric values use their round-trip decimal representation with the limits of .NET decimal precision; extremely small nonzero numeric values are approximated. Compact-number exponent operands are zero because the API does not format compact numbers.

The generated rules are derived from the locally installed Babel 2.18.0 CLDR dataset: 1,082 locale identifiers, reduced to 323 explicit lookup entries and 62 combined rule groups via locale inheritance. See `Babel-LICENSE.txt` and `CLDR-LICENSE.txt`. Unsupported locales retain a singular/other fallback (ordinal: other). This uses the bundled locale rules, not an online CLDR service. `Localization.ordinal(key, count[, args])` selects ordinal forms from the same existing translation catalog schema. No separate ordinal catalog format is required.

```lua
assert(Localization.pluralCategory(2,"sl")=="two")
assert(Localization.pluralCategory("1.0","en")=="other")
assert(Localization.pluralCategory(22,"en",true)=="two")
```

`Localization.bindDirection(element[, horizontal[, owner]])` subscribes to locale changes, applying `horizen-rtl` or `horizen-ltr` USS classes. With `horizontal=true`, it also sets the element's flex direction to RowReverse or Row. Bind explicitly on horizontal containers; author USS for alignment/margins. This does not implement bidirectional text shaping, mirroring of every control, complex-script rendering or a full locale-aware layout engine.

## Runtime development controls

In the Unity Editor run exactly one offline Horizen game, then open **Horizen > Development > Runtime Controls**. Select a previously loaded module by its dotted name and an imported Lua TextAsset, then choose **Validate and reload source**. The replacement is compiled without execution before the source revision is committed. The next `require` or `Modules.load` evaluates the new revision under the existing coroutine budget. Existing module references, entry point callbacks, attached components and running tasks are not automatically replaced; module initialization side effects are not rolled back. This is controlled module reload, not automatic filesystem watching or full hot swap.

Named cooperative checkpoints must be deliberately placed in yielding Lua tasks:

```lua
if DebugTools.isAvailable() then
    await(DebugTools.checkpoint("before-spawn", {score=42}))
end
```

Add the name in the Runtime Controls window to pause future matching checkpoints. The window displays a bounded preview of explicitly supplied portable state; Continue releases that operation. Next checkpoint also arms the next encountered checkpoint in the VM (not necessarily the same coroutine). A checkpoint pauses only the waiting coroutine, not Unity, other tasks, or native gameplay; do not use it in synchronous lifecycle callbacks. Unarmed or unavailable checkpoints complete normally on the next scheduler poll. A transition to a network session releases pending pauses. These controls are Editor-only and offline-only. There is no arbitrary Lua evaluator, source-line debugger, call-stack inspection, variable mutation, remote debugger or live coroutine serialization.

## Standalone build automation

Select the intended Windows x64, Linux x64 or macOS standalone target in the Editor. Register game content and scenes (for the sample run **Horizen > Setup Sample Game**). Use **Horizen > Development > Build Standalone Player** and select a new output path outside source/cache folders. The build validates scripts, manifest, localization catalogs, Addressables addresses and the enabled default scene list, builds Addressables, then calls `BuildPipeline.BuildPlayer`. Failed builds throw. Existing build outputs are not overwritten. The active target and default build scene list are used; the tool does not modify package manifests or select a Build Profile.

Batch example (replace paths with the actual installed Unity Editor and project):

```text
Unity.exe -batchmode -quit -projectPath C:\Horizen -buildTarget Win64 -executeMethod Horizen.Editor.StandaloneBuild.BuildFromCommandLine -horizenBuildOutput C:\Builds\Horizen.exe -logFile C:\Builds\build.log
```

Add `-horizenDevelopment` for a development build. Run EditMode and PlayMode tests separately before building. The build helper does not establish vendor RPC security or standalone qualification; run the existing NGO-only readiness audit and platform-specific smoke tests.

## Verification and limitations

`PriorityNineRuntimeTests` contains tests for stable-roster persistence across VMs, invalid snapshot rollback, presentation rollback, regional/ordinal rules, input bundle layout rejection and editor source reload/checkpoint resume. The sample also exercises stable-root checkpointing and cardinal/ordinal selection. Source structure, Lua syntax and ZIP integrity are checked at packaging; Unity compilation and native execution remain unverified. Qualify actual file locking, recovery, display settings, input devices, RTL fonts/layout and standalone build targets in Unity. Cloud saves, complete automatic scene/character/network snapshots, native source-level Lua debugging, full hot-swapping, cross-session native behavior state and distributed transactions remain outstanding. Priority 10 covers cross-system integration and the complete API audit before Stage 20.
