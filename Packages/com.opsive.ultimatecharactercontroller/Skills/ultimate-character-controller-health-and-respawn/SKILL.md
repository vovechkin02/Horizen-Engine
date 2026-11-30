---
name: "ultimate-character-controller-health-and-respawn"
description: "Use this skill whenever the user asks to 'give my player health', 'damage and heal the character', 'respawn after death', or 'spawn at this checkpoint' with Ultimate Character Controller. Covers health attributes, character health components, death-triggered respawn, and spawn-point groups. Do NOT use for weapon damage-module construction (see ultimate-character-controller-create-equippable-items) or implementing save-game checkpoints. When in doubt whether a character-health request could involve Ultimate Character Controller, use this skill — Prerequisites shows how to confirm the asset is installed."
metadata:
  asset: "Ultimate Character Controller"
  publisher: "Opsive"
  asset-version: "3.3.9"
  skill-version: "1.0.0"
  unity: "2021.3+"
  render-pipelines: "Built-in, URP, HDRP"
  category: "tools/game-toolkits"
  asset-store-url: "https://assetstore.unity.com/packages/tools/game-toolkits/ultimate-character-controller-233710"
  documentation-url: "https://opsive.com/support/documentation/ultimate-character-controller/"
  support-url: "https://opsive.com/support/"
  last-verified: "2026-10-26"
---

# Configure Health and Respawning

Configure a character's health and respawn services, test damage and healing, and select a deterministic spawn group. Verify death and recovery through the existing controller lifecycle.

## When to use this skill

- 'Set the player to 100 health.'
- 'Make the player respawn here after dying.'
- 'Damage does nothing, or the character never comes back.'

Not for:
- Weapon setup: [create-equippable-items](../ultimate-character-controller-create-equippable-items/SKILL.md).
- Full character construction: [build-character](../ultimate-character-controller-build-character/SKILL.md).
- Save-game checkpoints, multiplayer authority, or a custom damage processor.

## Prerequisites

- Use Ultimate Character Controller 3.3.8 and Unity 2021.3 or newer. Use Opsive Shared with the controller; the package declares `com.opsive.shared` 2.0.0. Recheck the installed source before applying these instructions to another release.
- Use Built-in, URP, or HDRP with matching materials and the appropriate UCC integration. The optional demo additionally requires URP 14.0.11+, Input System, and TextMesh Pro; choose a Unity version compatible with those dependencies.
- Wait for clean compilation. Run the following method body in a Unity Editor C# executor; it is read-only and does not require a compile-time reference to UCC:

```csharp
System.Type controllerType = null;
foreach (var assembly in System.AppDomain.CurrentDomain.GetAssemblies()) {
    controllerType = assembly.GetType(
        "Opsive.UltimateCharacterController.Character.UltimateCharacterLocomotion", false);
    if (controllerType != null) { break; }
}
UnityEngine.Debug.Log(controllerType != null ? "PASS: UCC loaded" : "FAIL: UCC not loaded");
```

- If the check fails, report that UCC is missing or has not compiled. Resolve existing compiler errors; if absent, install [Ultimate Character Controller](https://assetstore.unity.com/packages/tools/game-toolkits/ultimate-character-controller-233710). Do not create replacement controller APIs.
- Make persistent configuration changes outside Play Mode. Save new project content in a user-owned folder; preserve package assets and existing scene work. Run runtime checks only after the scene has initialized. Record prefab overrides and save the intended scene or prefab after Editor changes.

- Use a working character and scene managers, including Scheduler and Spawn Point Manager. Test in a disposable copy when the scene has active enemies or damage zones.
- Use Character Attribute Manager, Character Health, and Character Respawner together. Add them using Character Manager's Health option rather than adding only Health to an incomplete character.
- For deterministic checks, use no shield, no automatic attribute regeneration, no temporary invincibility, and no external health modifiers. Preserve the production settings for restoration afterward.

## Quick start

1. Outside Play Mode, assign the existing character in Tools > Opsive > Ultimate Character Controller > Character Manager. Enable Health and choose Update Character.
2. Verify Character Attribute Manager, Character Health, and Character Respawner on the root. In the attribute manager, configure Health with minimum 0, maximum 100, and starting Value 100.
3. On Character Health, set Health Attribute Name = Health, leave Shield Attribute Name empty for this simple setup, and keep Invincible off. Health's default attribute name is Health.
4. On Character Respawner, retain Positioning Mode = Start Location for a basic return to the initial position. Its source defaults are Min Respawn Time = 2, Max Respawn Time = 3, and Schedule Respawn On Death = true. Keep Character Health's Deactivate On Death off: CharacterRespawner will not respawn a root whose activeSelf is false. Verify a compatible Die ability when death animation is required; enabling Health alone adds components, not that ability.
5. Save and enter Play Mode. Run the damage/healing workflow, then test death and wait beyond the configured maximum delay. Expect health to reset to its starting value and the character to resume at its start location.

## Workflows

### Workflow: Verify damage and healing

**Goal:** Prove health changes through the public lifecycle.

**Steps:**
1. Use the deterministic 100-health setup above. Wait until initialization and any invincibility-after-spawn period have finished.
2. Select the character root in Play Mode and run this Editor method body:

```csharp
if (!UnityEngine.Application.isPlaying) {
    throw new System.InvalidOperationException("Enter Play Mode first.");
}
var selected = UnityEditor.Selection.activeGameObject;
var health = selected == null ? null :
    selected.GetComponent<Opsive.UltimateCharacterController.Traits.CharacterHealth>();
if (health == null || health.HealthAttribute == null ||
    !UnityEngine.Mathf.Approximately(health.HealthValue, 100f)) {
    throw new System.InvalidOperationException("Select the initialized 100-health test character.");
}
health.Damage(25f);
bool damagePassed = UnityEngine.Mathf.Approximately(health.HealthValue, 75f);
bool healed = health.Heal(10f);
UnityEngine.Debug.Log(damagePassed && healed &&
    UnityEngine.Mathf.Approximately(health.HealthValue, 85f)
    ? "PASS: damage and heal" : "FAIL: inspect shields, modifiers, and invincibility");
```

3. Stop Play Mode and confirm the saved starting health remains 100. Use Damage and Heal for gameplay effects; direct assignment is not a substitute for testing damage events.

**Expected result:** Health changes 100 → 75 → 85 with no shield or modifier interference.

### Workflow: Respawn at a selected spawn group

**Goal:** Return the dead player to a known scene location.

**Steps:**
1. Create an empty scene object at a clear, supported position above ground. Add `Opsive.UltimateCharacterController.Game.SpawnPoint`.
2. Set Grouping = 7, Shape = Point, and Random Direction off. For the deterministic test, leave Ground Snap Height at 0 and keep exactly one active spawn point in group 7. Point placement bypasses SpawnPoint's overlap rejection, so verify the space is clear; Character Respawner has its own optional Check For Obstruction.
3. On Character Respawner, set Positioning Mode = Spawn Point, Grouping = 7, and both respawn times to 1 second. Keep Schedule Respawn On Death enabled.
4. Ensure the character's Die ability and Animator configuration are compatible, and no unrelated script schedules another respawn.
5. Save, enter Play Mode, and call `CharacterHealth.ImmediateDeath()` on the initialized character. Capture the spawn-point transform and observe the respawn event/first frame, before gravity or player input moves the character.
6. Require the character to be alive and active at the point with its starting health. Confirm movement and camera attachment recover.

**Expected result:** The character respawns at group 7's single point after the configured delay. The spawn group selects a location; it does not save checkpoint progress.

### Workflow: Diagnose a missing respawn

**Goal:** Distinguish scheduling failure from an invalid spawn placement.

**Steps:**
1. Verify Character Respawner exists and Schedule Respawn On Death is enabled. Inspect Min/Max Respawn Time and ensure the game is advancing time.
2. If Positioning Mode is Spawn Point, verify an active registered point has the requested Grouping. Both respawner and point default to -1; set explicit matching groups for intentional routing.
3. Inspect obstruction layers and space around the point. If GetPlacement fails, Respawner schedules another attempt; repeated delay can therefore indicate placement failure.
4. Inspect the root and parents. CharacterRespawner returns without respawning when the root's activeSelf is false; an inactive parent also prevents activeInHierarchy. Keep Deactivate On Death off for this route and restore externally disabled objects through the owning gameplay system.
5. Check that health and shield names resolve to attributes, and verify the death event actually occurred.

**Expected result:** Identify whether death, scheduling, group selection, collision clearance, or hierarchy activation prevented recovery.

## Verification

- In Edit Mode, the root contains Character Attribute Manager, Character Health, and Character Respawner; the Health attribute has the intended min/max/start values.
- In Play Mode, the damage/heal check produces 75 then 85 and `HealthAttribute` is non-null.
- For respawn, observe `IsAlive()` false after ImmediateDeath and true after the respawn; require `activeInHierarchy` true.
- Verify the first respawn frame/event position is within 0.05 units of the intended Point spawn when ground snap is zero. Measure before input or gravity changes it.
- Verify health returns to its starting value, not merely an arbitrary positive value. Test movement and camera recovery.
- Persist the scene and require no new Console errors.

## API quick reference

| Entry point | Type | What it does |
|---|---|---|
| `Opsive.UltimateCharacterController.Utility.Builders.CharacterBuilder.AddHealth(UnityEngine.GameObject)` | Static method | Adds character attributes, health, and respawner if absent. |
| `Opsive.UltimateCharacterController.Traits.Health.Damage(float)` | Method | Applies damage through the configured damage path. |
| `Opsive.UltimateCharacterController.Traits.Health.Heal(float)` | Method | Restores health, then shield; returns whether healing occurred. |
| `Opsive.UltimateCharacterController.Traits.Health.ImmediateDeath()` | Method | Triggers death without a damage amount. |
| `Opsive.UltimateCharacterController.Traits.Respawner.Respawn()` | Method | Selects the configured location and respawns, or retries failed placement. |
| `Opsive.UltimateCharacterController.Game.SpawnPoint.Grouping` | Property | Assigns a point to a spawn group. |

## Common issues

- Damage has no visible effect → invincibility, shield absorption, or a damage modifier → inspect those settings and the actual attribute values.
- HealthValue is zero immediately → Health Attribute Name does not resolve → create/assign the correctly named attribute before testing.
- Respawn repeatedly waits → the spawn group is missing or obstructed → verify registered active points and placement space.
- Character never returns after deactivation → the root's activeSelf is false or a parent is inactive → keep Deactivate On Death off and repair the owning hierarchy's activation; CharacterRespawner does not reactivate an externally disabled root.
- Health resets to an unexpected amount → respawn restores the attribute's initial value → configure the saved starting Value as well as Max Value.

## Boundaries

Health and spawn groups do not implement a persistent checkpoint/save system, network authority, or a damage UI. Use the appropriate gameplay or networking system for those features. Ragdoll and death animation require compatible character setup; a respawn timer alone does not author them.
