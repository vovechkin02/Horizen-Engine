---
name: "ultimate-character-controller-configure-states"
description: "Use this skill whenever the user wants to 'change a setting while aiming', 'turn zoom off temporarily', 'make a preset for this character', or fix conflicting states in Ultimate Character Controller. Covers typed presets, selected public properties, state priority, blockers, activation, and restoring defaults. Do NOT use for implementing actions such as sprint or crouch (see ultimate-character-controller-configure-abilities) or configuring Animator state machines. When in doubt whether a gameplay-property request could involve Ultimate Character Controller, use this skill — Prerequisites shows how to confirm the asset is installed."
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

# Configure State Presets

Create a typed preset that overrides selected properties while a named state is active, then verify the original values return. Use state priority and blockers to resolve overlapping overrides predictably.

## When to use this skill

- 'Disable zoom while this state is active.'
- 'Reuse this tuning as a preset.'
- 'Why does one state override another?'

Not for:
- Ability behavior: [configure-abilities](../ultimate-character-controller-configure-abilities/SKILL.md).
- Initial camera setup: [configure-camera](../ultimate-character-controller-configure-camera/SKILL.md).
- Unity Animator states, saved-game persistence, or an AI state machine.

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

- Use a configured state-enabled owner and the scene's Opsive Shared State Manager. For the examples, use an initialized UCC Camera Controller with Can Zoom enabled.
- The property must have usable public get and set accessors. A property appearing in a picker is not proof that a read-only property can be overridden.
- Match the preset's recorded owner type. Use a unique project-owned preset asset when changes should not affect other characters or cameras.

## Quick start

1. Select Camera Controller outside Play Mode and set Can Zoom to true as the normal value.
2. Expand its States list, use the plus button, and choose Create New Preset. Save a new project-owned asset.
3. Name the added state NoZoom. Select the preset asset, use Add Property..., add CanZoom, and set it to false. Store only the property needed for this override.
4. Return to the camera and confirm the state references the preset. Leave Default last and save the scene and preset.
5. Enter Play Mode and use the activation check below. Expect CanZoom to become false during NoZoom and return to true when NoZoom is cleared.

## Workflows

### Workflow: Activate and restore a property override

**Goal:** Verify a complete state lifecycle without introducing gameplay logic.

**Steps:**
1. Complete Quick start with the NoZoom preset and no other state overriding CanZoom.
2. Select the initialized camera in Play Mode and run this Editor method body:

```csharp
if (!UnityEngine.Application.isPlaying) {
    throw new System.InvalidOperationException("Enter Play Mode first.");
}
var selected = UnityEditor.Selection.activeGameObject;
var camera = selected == null ? null :
    selected.GetComponent<Opsive.UltimateCharacterController.Camera.CameraController>();
if (camera == null) { throw new System.InvalidOperationException("Select the UCC camera."); }
bool original = camera.CanZoom;
bool during;
try {
    Opsive.Shared.StateSystem.StateManager.SetState(camera.gameObject, "NoZoom", true);
    during = camera.CanZoom;
} finally {
    Opsive.Shared.StateSystem.StateManager.SetState(camera.gameObject, "NoZoom", false);
}
UnityEngine.Debug.Log(original && !during && camera.CanZoom == original
    ? "PASS: override and restoration" : "FAIL: inspect preset and other active states");
```

3. Test the actual gameplay condition separately when one exists. A direct property check does not prove that an ability or item triggers the state.

**Expected result:** The requested property changes only while the state is active and restores afterward.

### Workflow: Resolve overlapping states

**Goal:** Make one active override win and optionally suppress another entirely.

**Steps:**
1. Create a second Camera Controller preset for state AllowZoom, storing CanZoom = true. Retain NoZoom with CanZoom = false and Default at the bottom.
2. Place NoZoom above AllowZoom. Activate both through StateManager in Play Mode; expect CanZoom false because the higher row wins for the overlapping property.
3. Clear NoZoom while keeping AllowZoom active; expect true. Clear AllowZoom and expect the baseline value.
4. If NoZoom must be suppressed whenever AllowZoom is active, configure NoZoom's Blocked By to include AllowZoom in Edit Mode. Do not create a blocker cycle.
5. Retest with both active; inspect both State.Active and State.IsBlocked(). A blocked state can remain marked active while its preset is skipped.

**Expected result:** Priority resolves a shared property, and an explicit blocker suppresses the intended state without changing the baseline.

### Workflow: Reuse a preset and connect an ability state

**Goal:** Apply a shared condition to compatible owners.

**Steps:**
1. On another owner of the same concrete type, choose States > plus > Add Existing Preset and select the compatible preset. Give the row the condition's exact state name.
2. For a condition driven by an ability, inspect the ability's State property. Speed Change defaults to Run; use that same name on the owner that should respond.
3. Verify actual ability activation reaches the intended owner or linked object. Do not assume unrelated scene objects share state names automatically.
4. Duplicate the preset before per-character tuning. Use Persist only to copy the current owner's values into properties already stored in that preset; it changes the shared asset.
5. Save and test both activation and deactivation.

**Expected result:** Compatible owners respond to the intended condition; per-character edits do not unintentionally alter a shared preset.

## Verification

- Each custom state has a unique name and a non-null typed preset; Default remains last.
- Inspect the preset's stored properties and values. Require a writable property and no unintended extra overrides.
- Confirm the NoZoom activation test changes CanZoom true → false → true.
- For priority testing, record the result with both states active and with each one individually active.
- For blockers, inspect `State.Active` and `State.IsBlocked()` separately.
- Save and reopen the owner and preset. Require no new Console errors.

## API quick reference

| Entry point | Type | What it does |
|---|---|---|
| `Opsive.Shared.StateSystem.StateManager.SetState(UnityEngine.GameObject, string, bool)` | Static method | Activates/deactivates a named state for a registered object and linked objects. |
| `Opsive.Shared.StateSystem.PersistablePreset` | Preset asset | Stores property values for a recorded owner type. |
| `Opsive.Shared.StateSystem.StateBehavior.States` | Property | Provides a state-enabled component's states. |
| `Opsive.Shared.StateSystem.StateObject.States` | Property | Provides states on nested objects such as abilities. |
| `Opsive.Shared.StateSystem.State.IsBlocked()` | Method | Reports whether blockers suppress a state. |

## Common issues

- State activates without changing the property → empty preset, wrong property/type, read-only property, or a blocker → inspect the preset and runtime owner.
- A different value wins → a higher-priority active state overrides it → inspect list order and overlapping properties.
- Default never returns → another active unblocked state still supplies the property → clear the responsible condition rather than writing directly over state-managed values.
- Editing one character changes others → a preset asset is shared → duplicate and reassign before tuning.
- Persist does not capture everything → it updates only properties already stored, with restrictions on UnityEngine.Object references → explicitly add supported properties and assign asset references in the preset.

## Boundaries

States override values; they do not start abilities, generate animations, detect gameplay conditions, or save player progress. Use an ability or other gameplay system to own the condition. Use Unity Animator tooling for animation state machines. Do not remove or repurpose the Default state.
