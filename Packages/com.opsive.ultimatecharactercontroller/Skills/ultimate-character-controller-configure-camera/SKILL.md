---
name: "ultimate-character-controller-configure-camera"
description: "Use this skill whenever the user asks to 'make the camera follow my player', 'switch between first and third person', 'fix my UCC camera', or configure camera views in Ultimate Character Controller. Covers Setup Manager camera creation, character attachment, view types, and perspective checks. Do NOT use for input rebinding (see ultimate-character-controller-configure-input) or building the player (see ultimate-character-controller-build-character). When in doubt whether a character-camera request could involve Ultimate Character Controller, use this skill — Prerequisites shows how to confirm the asset is installed."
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

# Configure the Character Camera

Attach a UCC Camera Controller to the intended player, configure compatible view types, and verify look and perspective switching. Preserve the connection between camera look direction and character locomotion.

## When to use this skill

- 'The camera does not follow my character.'
- 'Let the player switch between FPS and third person.'
- 'Set up a third-person adventure camera.'

Not for:
- Rebinding look or toggle keys: [configure-input](../ultimate-character-controller-configure-input/SKILL.md).
- Temporary property overrides: [configure-states](../ultimate-character-controller-configure-states/SKILL.md).
- Cinemachine integration, post-processing, or split-screen configuration.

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

- Prepare scene managers and a player with `Opsive.UltimateCharacterController.Character.UltimateCharacterLocomotion`.
- For Both, install both perspective implementations and configure corresponding character movement types. Use a camera assigned explicitly to this player when multiple characters exist.
- Distinguish a new camera from an existing Camera Controller: Setup Camera initializes missing controller components; it does not rebuild every existing view list.

## Quick start

1. Outside Play Mode, open Tools > Opsive > Ultimate Character Controller > Setup Manager and select Scene.
2. Under Camera Setup, choose Perspective = Third and Third Person View Type = Adventure, then Setup Camera. Expect a camera with Camera Controller and Camera Controller Handler.
3. On Camera Controller, assign Character to the intended character root. Retain Init Character On Awake unless the project's spawn logic attaches the character later.
4. Verify its View Types include `Opsive.UltimateCharacterController.ThirdPersonController.Camera.ViewTypes.Adventure` and select it as the third-person default.
5. Save and enter Play Mode. Move and look; expect the camera to follow the assigned root and supply look direction to the controller.

## Workflows

### Workflow: Repair camera attachment

**Goal:** Restore a camera that disables itself or follows the wrong player.

**Steps:**
1. Exit Play Mode and select the intended camera. Inspect Character, Init Character On Awake, and the view list.
2. Assign the existing UCC character explicitly. With automatic initialization and no assignment, the controller searches for the Player tag; it disables itself if that search fails.
3. Ensure the character has player input and a matching movement type. Set the view default to a type actually present in View Types.
4. Save, re-enter Play Mode, and verify Character and ActiveViewType on the runtime component.

**Expected result:** Camera Controller stays enabled and points to the intended Ultimate Character Locomotion root.

### Workflow: Enable first/third-person switching

**Goal:** Configure and exercise both perspectives.

**Steps:**
1. For a new controller, use Setup Manager > Scene with Perspective = Both, First Person View Type = Combat, and Third Person View Type = Adventure. Choose the starting perspective before Setup Camera.
2. For an existing controller, add the missing view types in its Inspector View Types list rather than deleting and recreating the camera. Set First Person View Type and Third Person View Type to the added types.
3. Enable Can Change Perspectives. This property defaults to true, but it does not create missing views. Camera Controller Handler uses Toggle Perspective as its default input name.
4. Verify the character has corresponding first- and third-person movement types and first-person visibility configuration.
5. In Play Mode with the camera selected, run this Editor method body to test first-person selection without relying on a physical key:

```csharp
if (!UnityEngine.Application.isPlaying) {
    throw new System.InvalidOperationException("Run after Play Mode initialization.");
}
var selected = UnityEditor.Selection.activeGameObject;
var camera = selected == null ? null :
    selected.GetComponent<Opsive.UltimateCharacterController.Camera.CameraController>();
if (camera == null || camera.Character == null ||
    string.IsNullOrEmpty(camera.FirstPersonViewTypeFullName)) {
    throw new System.InvalidOperationException("Select the initialized two-perspective camera.");
}
camera.SetPerspective(true, true);
UnityEngine.Debug.Log(camera.ActiveViewType != null && camera.ActiveViewType.FirstPersonPerspective
    ? "PASS: first person" : "FAIL: first person");
```

6. Call `SetPerspective(false, true)` on that controller and require `ActiveViewType.FirstPersonPerspective == false`. Then test the actual configured toggle input in both directions. Programmatic switching alone does not verify input wiring.

**Expected result:** Both views become active on request and remain attached to the same player.

### Workflow: Tune the camera anchor

**Goal:** Correct framing without changing the character's position.

**Steps:**
1. Select Camera Controller and identify its Anchor and Auto Anchor configuration. With Auto Anchor, verify the chosen humanoid bone exists.
2. Adjust Anchor Offset only for the required framing. Its source default is (0, 1.8, 0); a bone anchor can require a different offset from a root anchor.
3. Test idle and movement, then save the chosen values outside Play Mode. Configure view-specific distance or rotation on the view that owns those properties.

**Expected result:** The camera's framing follows the selected anchor without moving the player root.

## Verification

- The selected camera has `Opsive.UltimateCharacterController.Camera.CameraController` and `CameraControllerHandler`.
- In Play Mode, `Character` equals the intended root, `enabled` is true, and `ActiveViewType` is non-null.
- For Both, the two default type names identify entries in `ViewTypes`; switching produces both values of `ActiveViewType.FirstPersonPerspective`.
- Record camera transforms while providing look input; require a change consistent with the selected view. Move the character and verify the camera continues tracking.
- Save and reopen the scene to verify persistent defaults. Require no new missing-character, missing-view, or null-reference Console errors.

## API quick reference

| Entry point | Type | What it does |
|---|---|---|
| `Opsive.UltimateCharacterController.Camera.CameraController.Character` | Property | Attaches the camera to a character. |
| `Opsive.UltimateCharacterController.Camera.CameraController.SetPerspective(bool, bool)` | Method | Selects first/third-person view with optional immediate transition. |
| `Opsive.UltimateCharacterController.Camera.CameraController.SetViewType(System.Type, bool)` | Method | Selects an already configured view type. |
| `Opsive.UltimateCharacterController.Camera.CameraController.ActiveViewType` | Read-only property | Reports the active runtime view. |
| `Opsive.UltimateCharacterController.Camera.CameraControllerHandler.TogglePerspectiveInputName` | Property | Names the input used for player perspective switching. |

## Common issues

- Camera disables on startup → no assigned character and no valid Player-tagged root → assign Character before entering Play Mode.
- Both selected but switching fails → one perspective type/default is missing or the input name is unbound → inspect View Types, both defaults, Can Change Perspectives, and the handler input.
- Setup Camera appears to do nothing → an existing controller is already configured → edit that controller's views instead of repeating initialization.
- Camera jitters with body animation → anchor follows an animated bone → compare a stable root anchor and deliberate offset.
- First-person body fills the screen → incorrect visibility or anchor setup → fix character visibility using [build-character](../ultimate-character-controller-build-character/SKILL.md).

## Boundaries

A view type must already exist on the controller before SetViewType can select it. This skill does not install another camera system, build render-pipeline camera stacks, or implement split screen. Dedicated first- or third-person editions cannot switch to absent perspective content.
