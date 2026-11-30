---
name: "ultimate-character-controller-build-character"
description: "Use this skill whenever the user wants to 'make this model playable', 'add a third person controller', 'create an FPS character without a body', or update a character with Ultimate Character Controller. Covers Character Manager, perspective and rig choices, standard abilities, and optional character components. Do NOT use for camera-only changes (see ultimate-character-controller-configure-camera) or weapon construction (see ultimate-character-controller-create-equippable-items). When in doubt whether a playable-character request could involve Ultimate Character Controller, use this skill — Prerequisites shows how to confirm the asset is installed."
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

# Build a Playable Character

Build a controllable character from a scene model or create a bodyless first-person character. Configure only the systems required for the request, then verify movement before adding equipment or custom behavior.

## When to use this skill

- 'Turn this humanoid into a third person player.'
- 'I need an FPS controller with no visible body.'
- 'Add health to my existing character.'

Not for:
- Project installation: [setup-and-overview](../ultimate-character-controller-setup-and-overview/SKILL.md).
- Input troubleshooting alone: [configure-input](../ultimate-character-controller-configure-input/SKILL.md).
- Designing animation clips or implementing an AI decision system.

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

- Prepare scene managers, solid ground, and the matching camera using the setup and camera skills.
- For a visible humanoid, use a scene instance with a valid Humanoid Avatar, Head bone, and compatible Animator Controller. For a generic rig, supply its own compatible controller.
- The Character field accepts scene objects, not persistent prefab assets. Use an instance and save deliberate prefab changes afterward.

## Quick start

1. Place the chosen humanoid model instance above solid ground. Open Tools > Opsive > Ultimate Character Controller > Character Manager.
2. Assign the scene instance to Character. Choose Perspective = Third and Third Person Movement = Adventure. Keep Animator enabled; assign the model, Model Type = Humanoid, and a compatible Animator Controller. Expect model validation to pass.
3. Leave AI Agent off and Standard Abilities on. Select the project's input route. Disable Items for this movement-only task so no Item Collection or Item Set Rule is required. Disable optional systems the task does not need.
4. Resolve the displayed errors and choose Build Character. Expect Ultimate Character Locomotion and its generated hierarchy on the character.
5. Explicitly assign the built root to the scene's Camera Controller. Save, enter Play Mode, and test forward movement, look, and jump on clear ground. Expect the character and camera to respond together.

## Workflows

### Workflow: Create a bodyless first-person player

**Goal:** Make a first-person prototype without a model or Animator.

**Steps:**
1. Prepare a fresh scene's managers and a first-person camera. Open Character Manager with Character empty and choose Perspective = First.
2. Disable Animator. Choose First Person Movement = Combat. Disable Items, Unity IK, Foot Effects, and Ragdoll for this prototype; retain Standard Abilities and the correct player input route.
3. Choose Build Character after validation clears. Inspect the generated root and collider hierarchy.
4. Assign the root to Camera Controller, position it above solid ground, save, and test in Play Mode.

**Expected result:** A player-controlled root has Ultimate Character Locomotion, colliders, and an input proxy; no Animator is required. Movement and camera look work.

### Workflow: Update an existing character

**Goal:** Change supported optional systems without creating another character.

**Steps:**
1. Exit Play Mode. Record the selected root and current prefab relationship. Open Character Manager and assign the existing UCC scene character.
2. Confirm the action reads Update Character. Review the populated configuration before changing the requested option.
3. To add health, enable Health and update; verify Character Attribute Manager, Character Health, and Character Respawner. Use [health-and-respawn](../ultimate-character-controller-health-and-respawn/SKILL.md) for damage and death configuration.
4. To add item support, select an Item Collection and Item Set Rule and configure the required slots before updating. Continue with [create-equippable-items](../ultimate-character-controller-create-equippable-items/SKILL.md).
5. Save and retest movement and camera attachment. Do not assume the update operation safely converts every rig or perspective layout; inspect the actual generated hierarchy.

**Expected result:** The same character root retains its locomotion and requested components are added without a duplicate player.

### Workflow: Choose first-person visibility for a visible model

**Goal:** Prevent the visible body from obstructing the first-person view.

**Steps:**
1. Use Perspective = First or Both only when matching controller content is installed.
2. In Character Manager, configure the supplied first-person objects and the third-person objects that must be hidden in first-person view. Use the intended model parts; do not hide the whole player root.
3. Match camera view types to the character's available movement types. For Both, verify each perspective before configuring items.
4. Save and test switching while moving.

**Expected result:** The selected third-person renderers do not obstruct first-person view and return for the third-person presentation.

## Verification

Run this method body in an Editor C# executor with the built character root selected, after leaving Play Mode:

```csharp
var root = UnityEditor.Selection.activeGameObject;
var locomotion = root == null ? null :
    root.GetComponent<Opsive.UltimateCharacterController.Character.UltimateCharacterLocomotion>();
var proxy = root == null ? null :
    root.GetComponent<Opsive.Shared.Input.PlayerInputProxy>();
bool passed = locomotion != null && proxy != null && proxy.PlayerInput != null &&
    root.GetComponentsInChildren<UnityEngine.Collider>(true).Length > 0;
UnityEngine.Debug.Log(passed ? "PASS: player structure" : "FAIL: player structure");
```

- For a humanoid route, confirm the model Animator has a valid humanoid Avatar and the intended controller.
- For a bodyless route, verify no model Animator is required and the selected first-person movement type exists.
- Record a position before and after forward input on clear ground; require a measurable displacement and camera response. Confirm jumping leaves and returns to the ground.
- Verify the saved scene retains the configuration and produces no new Console errors.

## API quick reference

| Entry point | Type | What it does |
|---|---|---|
| `Opsive.UltimateCharacterController.Editor.Managers.CharacterManager` | Editor manager | Validates and builds or updates characters. |
| `Opsive.UltimateCharacterController.Character.UltimateCharacterLocomotion` | Component | Owns movement types and abilities. |
| `Opsive.UltimateCharacterController.Utility.Builders.CharacterBuilder.AddHealth(UnityEngine.GameObject)` | Static method | Adds the three character health components. |
| `Opsive.Shared.Input.PlayerInputProxy.PlayerInput` | Component property | References the character's input implementation. |

Prefer Character Manager for full builds: CharacterBuilder.BuildCharacter has conditional Input System arguments and does not by itself perform every manager workflow.

## Common issues

- Build Character disabled → invalid model, Avatar, item collection, or slot configuration → resolve the manager's actual validation messages.
- Empty Character with Animator enabled → no rig is available → assign a scene model or disable Animator for a bodyless build.
- Character falls through the floor → no solid collider or incompatible layer filtering → inspect ground and Solid Object Layers before changing gravity.
- Character builds but cannot move → player input is missing, AI Agent is enabled, or camera/look source is absent → verify the input proxy and camera assignment.
- Bodyless crouch expected to animate → there is no Animator → use Height Change's collider adjustment and verify clearance.

## Boundaries

Character Manager assembles components; it does not author a valid Avatar, animation clips, or a generic rig's Animator Controller. AI Agent changes the control route but does not supply decision-making. First/Third/Both availability depends on installed edition content. Keep complex rig migrations and additional models outside this basic build workflow.
