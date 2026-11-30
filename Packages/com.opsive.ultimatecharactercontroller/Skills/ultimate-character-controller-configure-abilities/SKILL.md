---
name: "ultimate-character-controller-configure-abilities"
description: "Use this skill whenever the user wants to 'add sprint', 'make my character crouch', 'change the jump', 'start an ability from code', or fix an ability that will not start in Ultimate Character Controller. Covers built-in Jump, Speed Change, Height Change, activation, priority, and verification. Do NOT use for equipping or firing items (see ultimate-character-controller-create-equippable-items) or rebinding controls (see ultimate-character-controller-configure-input). When in doubt whether a character-ability request could involve Ultimate Character Controller, use this skill — Prerequisites shows how to confirm the asset is installed."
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

# Configure Character Abilities

Configure built-in locomotion abilities and test their start, active, and stop behavior. Use the controller's serialized ability list and lifecycle methods so conditions, priority, and state changes remain effective.

## When to use this skill

- 'Add hold-to-sprint and toggle crouch.'
- 'Make the jump stronger.'
- 'Why does this ability refuse to start?'

Not for:
- Weapon/item abilities: [create-equippable-items](../ultimate-character-controller-create-equippable-items/SKILL.md).
- State-only tuning: [configure-states](../ultimate-character-controller-configure-states/SKILL.md).
- Paid traversal add-ons or new custom ability implementations.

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

- Start with a working player, camera, input route, and ground collider. Inspect existing Abilities before adding another instance.
- Abilities derive from `Opsive.Shared.StateSystem.StateObject`, not MonoBehaviour. Do not use AddComponent to add Jump, SpeedChange, or HeightChange.
- Confirm the Animator supports the requested behavior, or use a deliberate bodyless prototype for collider-only checks.

## Quick start

1. Select the character root. Expand Ultimate Character Locomotion > Abilities and look for Speed Change.
2. If absent, use the list's plus button to add Speed Change. Select the row; keep Enabled on.
3. Use Input Names = Change Speeds, Start Type = Button Down Continuous, and Stop Type = Button Up. These are its builder defaults. Retain State = Run and Speed Change Multiplier = 2 unless different tuning was requested.
4. Verify the input route supplies Change Speeds. Save, enter Play Mode, move forward, and hold the mapped sprint input. Require Speed Change to become active; release and require it to stop.
5. Compare equal-duration movement with and without the ability. Its multiplier affects the input/animation path; do not promise a precise world-space speed ratio for every Animator configuration.

## Workflows

### Workflow: Configure jumping

**Goal:** Change jump strength while retaining its conditions.

**Steps:**
1. Find Jump in Abilities or add it with the plus button.
2. Keep its default Jump input, Button Down start, and Automatic stop for a conventional player jump.
3. Adjust Force from its source default 0.2 only when requested. Grounded Grace Period defaults to 0.05 seconds; it permits a short jump after leaving ground.
4. Preserve ceiling and ground checks. Enter Play Mode on flat, unobstructed ground and test a complete takeoff/landing.
5. Compare apex height when tuning Force; do not interpret Force as a height in meters.

**Expected result:** Jump activates during ascent, ends according to its automatic stop condition, and returns control without leaving a persistent override.

### Workflow: Configure crouch and sprint interaction

**Goal:** Toggle crouch and prevent sprint while crouched.

**Steps:**
1. Find or add Height Change. Use Input Names = Crouch, Start Type = Button Down, and Stop Type = Button Toggle.
2. Keep Allow Speed Change off for the requested exclusion. The source default is false; Height Change is concurrent by default, so list ordering alone is not the whole interaction rule.
3. For a bodyless character, inspect Capsule Collider Height Adjustment, default -0.4. For an animated character, verify the supported crouch animation and collider positioning rather than expecting that bodyless adjustment to drive the rig.
4. Save and test crouch, attempt sprint, then attempt to stand under a low obstacle and again in clear space.

**Expected result:** Crouch activates, excludes Speed Change as configured, and cannot stand into an obstruction.

### Workflow: Start and stop an ability from code

**Goal:** Exercise lifecycle behavior without bypassing validation.

**Steps:**
1. Configure the ability in Edit Mode. Use Manual start/stop when gameplay code owns it; retain input-driven settings when testing player controls.
2. For an isolated Speed Change lifecycle test, set Require Movement false before entering Play Mode. Its default true otherwise prevents starting while idle.
3. In Play Mode, select the character root and run this Editor method body:

```csharp
if (!UnityEngine.Application.isPlaying) {
    throw new System.InvalidOperationException("Enter Play Mode first.");
}
var selected = UnityEditor.Selection.activeGameObject;
var locomotion = selected == null ? null :
    selected.GetComponent<Opsive.UltimateCharacterController.Character.UltimateCharacterLocomotion>();
var speed = locomotion == null ? null :
    locomotion.GetAbility<Opsive.UltimateCharacterController.Character.Abilities.SpeedChange>();
if (speed == null) { throw new System.InvalidOperationException("Select a character with Speed Change."); }
bool started = locomotion.TryStartAbility(speed);
bool active = speed.IsActive;
bool stopped = locomotion.TryStopAbility(speed);
UnityEngine.Debug.Log(started && active && stopped && !speed.IsActive
    ? "PASS: ability lifecycle" : "FAIL: inspect conditions and priority");
```

4. Restore the intended input and Require Movement configuration in Edit Mode after the isolated test.
5. If a start fails, inspect Enabled, the concrete ability's conditions, and blocking/interruption rules. Place critical non-concurrent behaviors higher in Abilities when they must take priority; do not force-start to conceal configuration errors.

**Expected result:** A valid start makes IsActive true, and a valid stop clears it without bypassing conditions.

## Verification

- The intended concrete ability appears in `UltimateCharacterLocomotion.Abilities`, with no unintended duplicate.
- Inspect Enabled, StartType, StopType, InputNames, and the requested ability-specific properties.
- Test active and inactive transitions through both the isolated runtime check and the intended input.
- For crouch, compare collider height/clearance and verify standing succeeds only in clear space. For jump, record vertical displacement and return to grounded movement.
- Check the saved scene and confirm no new Console errors.

## API quick reference

| Entry point | Type | What it does |
|---|---|---|
| `Opsive.UltimateCharacterController.Utility.Builders.AbilityBuilder.AddAbility(Opsive.UltimateCharacterController.Character.UltimateCharacterLocomotion, System.Type)` | Static method | Adds an ability and applies its declared defaults; use in Edit Mode and persist the owner. |
| `Opsive.UltimateCharacterController.Character.UltimateCharacterLocomotion.GetAbility<T>(int)` | Method | Finds an ability; omitted index defaults to -1. |
| `Opsive.UltimateCharacterController.Character.UltimateCharacterLocomotion.TryStartAbility(Opsive.UltimateCharacterController.Character.Abilities.Ability, bool, bool)` | Method | Attempts activation; both bypass flags default to false. |
| `Opsive.UltimateCharacterController.Character.UltimateCharacterLocomotion.TryStopAbility(Opsive.UltimateCharacterController.Character.Abilities.Ability, bool)` | Method | Attempts stopping; force defaults to false. |
| `Opsive.UltimateCharacterController.Character.Abilities.Ability.IsActive` | Read-only property | Reports lifecycle state. |

## Common issues

- Sprint never starts while idle → Require Movement defaults to true → move during the test or deliberately disable the requirement.
- Ability appears enabled but does not activate → its conditions or another ability block it → inspect TryStartAbility's result and priority; do not ignore CanStart checks.
- Crouch does not shrink an animated character using the bodyless setting → its collider adjustment is for characters without an Animator → verify crouch animation and collider positioning.
- Animation does not match an active ability → Animator parameters/transitions are absent or incompatible → use a compatible controller and the intended ability index.
- Configuration disappears after testing → changes were made only in Play Mode → repeat the intended changes on the saved Edit Mode owner.

## Boundaries

This skill configures built-in behaviors, not custom ability code, add-on traversal, or animation production. Use Item Abilities for equip, aim, use, and reload. Do not call protected lifecycle methods or edit IsActive directly; use the locomotion controller's public lifecycle methods.
