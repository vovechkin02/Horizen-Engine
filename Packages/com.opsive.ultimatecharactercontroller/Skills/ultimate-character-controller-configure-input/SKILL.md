---
name: "ultimate-character-controller-configure-input"
description: "Use this skill whenever the user asks to 'hook up my controls', 'use the new input system', 'rebind jump', or fix a player that does not respond in Ultimate Character Controller. Covers Unity Input System and legacy Input Manager routes, Opsive input adapters, proxy references, and matching action names. Do NOT use for changing ability behavior (see ultimate-character-controller-configure-abilities) or camera view setup (see ultimate-character-controller-configure-camera). When in doubt whether a character-input request could involve Ultimate Character Controller, use this skill — Prerequisites shows how to confirm the asset is installed."
metadata:
  asset: "Ultimate Character Controller"
  publisher: "Opsive"
  asset-version: "3.3.9"
  skill-version: "1.2.0"
  unity: "2021.3+"
  render-pipelines: "Built-in, URP, HDRP"
  category: "tools/game-toolkits"
  asset-store-url: "https://assetstore.unity.com/packages/tools/game-toolkits/ultimate-character-controller-233710"
  documentation-url: "https://opsive.com/support/documentation/ultimate-character-controller/"
  support-url: "https://opsive.com/support/"
  last-verified: "2026-11-07"
---

# Configure Character Input

Connect a player character to the intended Unity input backend and validate the complete path from input action to movement or ability. Preserve custom mappings while repairing missing references or mismatched names.

## When to use this skill

- 'My player does not move even though the camera is there.'
- 'Switch this character to Input System.'
- 'Use my custom jump binding.'

Not for:
- Character or camera construction: [build-character](../ultimate-character-controller-build-character/SKILL.md), [configure-camera](../ultimate-character-controller-configure-camera/SKILL.md).
- Ability start/stop logic: [configure-abilities](../ultimate-character-controller-configure-abilities/SKILL.md).
- Third-party input integrations, AI decisions, split-screen pairing, or mobile UI authoring.

## Prerequisites

- Use Ultimate Character Controller 3.3.9 and Unity 2021.3 or newer. Use Opsive Shared with the controller; the package declares `com.opsive.shared` 2.0.0. Recheck the installed source before applying these instructions to another release.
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

- Confirm which backend the project intends to use before changing it. For Input System, install/enable Unity's package and wait for compilation with `ENABLE_INPUT_SYSTEM`.
- Use a player character, with AI Agent disabled, a valid camera, and known working ground. For custom actions, supply an action map containing the names the UCC input implementation requests.
- Verify the character's `Opsive.Shared.Input.PlayerInputProxy`; Unity's PlayerInput component alone is not the Opsive adapter.

## Quick start

1. Open Tools > Opsive > Ultimate Character Controller > Character Manager with the intended scene character. Keep AI Agent off.
2. Enable Input System, then Build Character or Update Character as appropriate. The option appears only when the backend is enabled and compiled.
3. Inspect Player Input Proxy on the character. Its Player Input reference must point to `Opsive.Shared.Input.InputSystem.UnityInputSystem` on the generated input object.
4. On that input object, inspect `UnityEngine.InputSystem.PlayerInput`. Assign the supplied CharacterInput actions if missing, and set Default Map to Gameplay. The builder sets the default action-map string to Gameplay; verify the asset actually contains that map.
5. Save, enter Play Mode, and verify currentActionMap is enabled. Test movement, look, and Jump using their actual bindings. Expect the corresponding character behavior.

## Workflows

### Workflow: Repair the proxy and action map

**Goal:** Repair an existing Input System player without replacing custom bindings.

**Steps:**
1. Exit Play Mode. Find the character's Player Input Proxy and follow its Player Input reference. If empty, locate the intended Opsive Unity Input System adapter and assign it.
2. On the adapter's GameObject, verify Unity PlayerInput exists, has the intended action asset, and names a real default map.
3. Check the active map supplies each requested name. The Opsive adapter searches Unity PlayerInput.currentActionMap; a matching action in another inactive map is insufficient.
4. In Play Mode, follow the proxy reference again. The input object can move beneath the scheduler during initialization, so do not diagnose it as missing solely because it is no longer a child of the character.
5. Check input enablement and cursor/focus state, then test the mapped input and the downstream behavior.

**Expected result:** The proxy references the adapter, the intended action map is active, and the mapped input reaches the player.

### Workflow: Rebind a control without renaming its UCC action

**Goal:** Change the physical binding while preserving the ability's input name.

**Steps:**
1. Locate the action asset actually used by this player's Unity PlayerInput. Duplicate supplied/shared content into a project-owned location if only this player should change.
2. In that asset, change the binding for the action named by the ability, such as Jump. Keep the action name and compatible action value type.
3. Assign the modified asset and ensure the selected default map contains the action.
4. Verify Jump's Input Names still includes Jump. For camera switching, check Camera Controller Handler's Toggle Perspective Input Name; its default is Toggle Perspective.
5. Save and test the new binding. Test the old binding according to whether it was replaced or deliberately retained.

**Expected result:** The new control activates the same named action and intended ability without altering unrelated bindings.

### Workflow: Configure Top Down mouse and twin-stick aiming

**Goal:** Keep movement and aim independent while supporting mouse and gamepad control schemes.

**Steps:**
1. Follow the player's proxy to the Opsive Unity Input System component and its Unity PlayerInput. Keep Look In Move Direction off on the Top Down Movement Type.
2. Check the installed provider source. An unconditional `IsControllerConnected() { return true; }` incorrectly classifies mouse input. Use the corrected provider and base PlayerInput together: they synchronize `ControllerConnected` and `IsControllerConnected()` from enabled, added gamepads or joysticks paired to this player. A global `Gamepad.current != null` check does not establish this player's device ownership.
3. For mouse aiming, turn Disable Cursor off on the Opsive component. Top Down uses the absolute mouse screen position; clicking or focusing the Game view must not lock the pointer at the center.
4. For twin-stick aiming, pair this player's gamepad, hide the cursor, and bind Horizontal Look Input Name and Vertical Look Input Name to the right-stick axes. The supplied action names Mouse X and Mouse Y are also used for gamepad bindings. A visible cursor takes precedence over stick aiming.
5. For automatic switching in a single-player game, allow Unity PlayerInput to switch control schemes. Leave Disable Cursor off in the default input state and use a preset in the state named by Connected Controller State (default ConnectedController) to enable Disable Cursor for the controller scheme. Physical attachment alone does not determine which scheme is paired.
6. In Play Mode, aim with the mouse after clicking the Game view, switch to the right stick, then return to mouse input while leaving the gamepad connected. Verify character facing and item aim, and repeat after removing and reconnecting the gamepad. Check both controller-state APIs after an input update.

**Expected result:** Mouse aiming retains a movable pointer; hidden-cursor controller aiming follows the right stick. The two controller-state APIs agree and another player's controller does not select this player's stick aiming.

### Workflow: Configure legacy Input Manager controls

**Goal:** Use the existing project's legacy backend deliberately.

**Steps:**
1. Confirm the legacy backend is enabled. Preserve custom mappings before using setup actions.
2. Open Tools > Opsive > Ultimate Character Controller > Setup Manager, select Project, and use Update Buttons under Input Manager Button Mappings only when the supplied mappings are wanted.
3. In Character Manager, leave Input System off, keep AI Agent off, and build/update.
4. Verify the proxy references `Opsive.Shared.Input.InputManager.UnityInput`.
5. Match the legacy input names to the configured movement/look fields and ability Input Names. The supplied mappings include Horizontal, Vertical, Mouse X, Mouse Y, and Jump.
6. Save and test movement, look, and the requested button.

**Expected result:** The legacy adapter reads valid mappings and drives the character without an Input System action asset.

## Verification

With a player root selected, run this Editor method body. It remains compilable when the Input System package is absent:

```csharp
var selected = UnityEditor.Selection.activeGameObject;
var proxy = selected == null ? null : selected.GetComponent<Opsive.Shared.Input.PlayerInputProxy>();
bool passed = proxy != null && proxy.PlayerInput != null;
#if ENABLE_INPUT_SYSTEM
if (passed && proxy.PlayerInput is Opsive.Shared.Input.InputSystem.UnityInputSystem) {
    var input = proxy.PlayerInput.GetComponent<UnityEngine.InputSystem.PlayerInput>();
    passed = input != null && input.actions != null &&
        input.actions.FindActionMap(input.defaultActionMap, false) != null;
    if (UnityEngine.Application.isPlaying) {
        passed = passed && input.currentActionMap != null && input.currentActionMap.enabled;
    }
}
#endif
UnityEngine.Debug.Log(passed ? "PASS: input wiring" : "FAIL: input wiring");
```

- This check validates wiring, not bindings. Confirm the requested action has a usable binding and receives input from the intended device.
- For UI input, inspect the scene's EventSystem. With Active Input Handling set to Input System Package (New), verify that the enabled module is Input System UI Input Module. Check its assigned actions and test the affected UI in Play Mode.
- Observe a measurable position change from movement, camera change from look, and ability activation from the requested button.
- For rebinding, verify unrelated bindings remain present and only the intended asset/reference changed.
- Require no new Console errors, including missing input-name errors.

## API quick reference

| Entry point | Type | What it does |
|---|---|---|
| `Opsive.Shared.Input.PlayerInputProxy.PlayerInput` | Property | References the active Opsive input implementation. |
| `Opsive.Shared.Input.InputSystem.UnityInputSystem` | Component | Adapts Unity Input System actions for UCC. |
| `Opsive.Shared.Input.InputManager.UnityInput` | Component | Adapts legacy Unity inputs for UCC. |
| `Opsive.UltimateCharacterController.Editor.Managers.ManagerUtility.FindInputSystemActions()` | Editor method, ENABLE_INPUT_SYSTEM | Finds the supplied action asset by GUID; may return null. |
| `Opsive.UltimateCharacterController.Character.Abilities.Ability.InputNames` | Property | Lists the input names requested by an ability. |

## Common issues

- Input System option missing → backend not enabled/compiled → finish package and backend configuration, then reopen Character Manager.
- Unity PlayerInput exists but UCC receives nothing → Opsive adapter/proxy is absent or disconnected → repair that reference chain.
- Custom action exists but is ignored → its map is inactive or its name differs from the requested string → inspect currentActionMap and exact names.
- Input object disappears from the character hierarchy → proxy initialization reparents it → follow Player Input Proxy.PlayerInput.
- Keyboard or mouse test fails while UI has focus → input focus/cursor conditions differ → focus the intended gameplay surface and inspect gameplay input enablement.
- Top Down faces one fixed direction after clicking the Game view → Disable Cursor locks the absolute pointer → leave it off for mouse aiming; coordinate cursor capture with paired controller state when switching devices.
- Top Down mouse and stick behavior disagree → an older provider hard-codes controller detection or its method/property disagree → update UnityInputSystem and base PlayerInput together, then verify the paired scheme, cursor visibility, and look-action bindings.

## Boundaries

Do not apply legacy Update Buttons to repair an Input System action asset. This skill does not configure Rewired, InControl, device pairing for multiple local players, or on-screen UI. Use the relevant integration for those routes; keep input lookup separate from ability eligibility and camera construction.
