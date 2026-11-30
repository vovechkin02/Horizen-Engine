---
name: "ultimate-character-controller-setup-and-overview"
description: "Use this skill whenever the user asks to set up Ultimate Character Controller, 'get this controller working', 'check if UCC is installed', 'prepare my scene', or 'open the demo'. Covers installation checks, project layers, pipeline integration, optional samples, and scene managers. Do NOT use for building a character (see ultimate-character-controller-build-character) or creating weapons (see ultimate-character-controller-create-equippable-items). When in doubt whether a character-controller setup request could involve Ultimate Character Controller, use this skill — Prerequisites shows how to confirm the asset is installed."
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

# Set Up Ultimate Character Controller

Verify the controller installation, configure the required project services, and prepare a scene for a playable character. Identify the correct next skill before changing character, camera, or inventory behavior.

## When to use this skill

- 'I imported UCC; what do I do next?'
- 'Set up this empty scene for a character.'
- 'The demo is missing or everything is pink.'

Not for:
- Character construction: [build-character](../ultimate-character-controller-build-character/SKILL.md).
- Control bindings: [configure-input](../ultimate-character-controller-configure-input/SKILL.md).
- Upgrading Version 2 content or converting an entire project's rendering pipeline.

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

- Identify the desired perspective, input backend, and active render pipeline. Check occupied layer slots before applying UCC's layer setup.
- Confirm the selected product includes the requested perspective. `FIRST_PERSON_CONTROLLER` and `THIRD_PERSON_CONTROLLER` are maintained by UCC's `DefineCompilerSymbols`; do not manufacture symbols for missing content.

## Quick start

1. Open Tools > Opsive > Ultimate Character Controller > Setup Manager. Expect Scene, Sample, and Project tabs.
2. Select Project. For an Input System project, use Update Layers only after reviewing layer conflicts; import the matching integration under Render Pipeline if needed. For a fresh legacy-input project, Update Buttons and Layers is the combined Built-in action; SRP projects show Update Buttons, Layers, and Render Pipeline. Expect the relevant setup warnings to clear after imports finish.
3. Select Scene and choose Add Managers under Manager Setup. Expect a Game object, or reuse of an existing scheduler object, with the UCC managers.
4. Save the scene. Use [build-character](../ultimate-character-controller-build-character/SKILL.md) and [configure-camera](../ultimate-character-controller-configure-camera/SKILL.md) for a playable result. At this checkpoint the scene contains the manager components; it need not contain a character yet.

## Workflows

### Workflow: Verify installation and locate content

**Goal:** Establish what is installed without importing duplicate copies.

**Steps:**
1. Run the install check. Inspect `Opsive.UltimateCharacterController.Utility.AssetInfo.Version` for the runtime release. Confirm Opsive Shared is present and compilation is clean.
2. Locate the package through Unity's Package Manager or the Project window. In a package installation, runtime code is in `Packages/com.opsive.ultimatecharactercontroller/Runtime`, editor code in `Editor`, and pipeline integration archives in `Integrations`.
3. Inspect the installed package's sample declaration and resolved location. Discover `Demo.unity` and `CharacterContainer.prefab` by asset search instead of hard-coding a sample import destination.
4. Treat missing perspective types or a missing Shared assembly as an installation problem. Reimport the appropriate supplied content and wait for compilation before using managers.

**Expected result:** Record the runtime version, available perspectives, package location, pipeline, and input route.

### Workflow: Prepare scene managers without changing project settings

**Goal:** Add the services to an otherwise configured scene.

**Steps:**
1. Exit Play Mode and choose the intended scene. Inspect existing managers to avoid treating a second loaded scene as the target.
2. Use Setup Manager > Scene > Add Managers, or run this Editor method body:

```csharp
if (UnityEditor.EditorApplication.isPlaying) {
    throw new System.InvalidOperationException("Exit Play Mode before scene setup.");
}
Opsive.UltimateCharacterController.Editor.Managers.SetupManager.AddManagers();
UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(
    UnityEngine.SceneManagement.SceneManager.GetActiveScene());
```

3. Inspect the created or reused manager object and save the scene. The builder looks for a scheduler to reuse; investigate pre-existing duplicated services instead of repeatedly running setup.

**Expected result:** The scene contains Simulation Manager, Object Pool, Scheduler, Surface Manager, Decal Manager, Audio Manager, Spawn Point Manager, State Manager, and Layer Manager.

### Workflow: Open the optional demo

**Goal:** Inspect a configured example in a compatible project.

**Steps:**
1. Confirm URP 14.0.11+, Input System, and TextMesh Pro are available. Use a compatible Unity version; the controller's minimum version alone does not guarantee sample dependency compatibility.
2. Preserve any previous customized sample before importing: the import helper uses OverridePreviousImports.
3. Open Setup Manager > Sample and choose Import Sample only if the package's declared sample resolves. This also imports the UCC URP integration. If resolution fails, report the missing sample and use a complete distribution; do not rename package directories blindly.
4. Locate and open the imported `Demo.unity`. Let compilation and shader import finish, then enter Play Mode.

**Expected result:** The imported demo opens without missing scripts or import errors. Verify movement and camera response before using it as a reference.

## Verification

- The install check logs PASS and `AssetInfo.Version` reports 3.3.8 for this documented release.
- Tools > Opsive > Ultimate Character Controller > Setup Manager opens.
- In the prepared scene, exactly one intended manager set contains `Opsive.UltimateCharacterController.Game.SimulationManager`, `Opsive.UltimateCharacterController.Game.Scheduler`, and `Opsive.Shared.StateSystem.StateManager`.
- Verify requested setup changes in the saved scene and project settings; do not infer success from clicking a button.
- If testing the sample, verify the located scene and CharacterContainer prefab exist and have no missing scripts. Check for new Console errors after import and Play Mode.

## API quick reference

| Entry point | Type | What it does |
|---|---|---|
| `Opsive.UltimateCharacterController.Utility.AssetInfo.Version` | Static property | Reports the controller runtime release. |
| `Opsive.UltimateCharacterController.Editor.Managers.SetupManager.AddManagers()` | Editor method | Adds scene manager components. |
| `Opsive.UltimateCharacterController.Game.SimulationManager` | Component | Coordinates controller simulation. |
| `Opsive.UltimateCharacterController.Editor.Utility.DefineCompilerSymbols` | Editor initialization class | Maintains feature symbols from installed content. |

Use the sibling skills for:
- [Build a character](../ultimate-character-controller-build-character/SKILL.md): create or update a player character.
- [Configure a camera](../ultimate-character-controller-configure-camera/SKILL.md): attach views and switch perspectives.
- [Configure abilities](../ultimate-character-controller-configure-abilities/SKILL.md): jump, sprint, crouch, and activation.
- [Create equippable items](../ultimate-character-controller-create-equippable-items/SKILL.md): definitions, items, inventory, and equip checks.
- [Configure input](../ultimate-character-controller-configure-input/SKILL.md): Input System or legacy controls.
- [Configure states](../ultimate-character-controller-configure-states/SKILL.md): temporary property presets.
- [Health and respawn](../ultimate-character-controller-health-and-respawn/SKILL.md): damage, healing, death, and spawn groups.

## Common issues

- Manager menu missing → scripts have not compiled or installation is incomplete → resolve compiler/import errors before scene setup.
- Pink materials → materials do not match the active pipeline → inspect the UCC pipeline integration and affected materials; importing an integration is not a whole-project material conversion.
- Import Sample cannot find assets → declared sample content cannot be resolved → locate the complete supplied sample and report the failing package path.
- Custom controls changed → combined setup applied legacy mappings → restore the backed-up mappings and use individual layer/pipeline actions.
- Wrong collision behavior after setup → existing custom layers conflict with UCC's layer assumptions → compare layer configuration before applying further changes.

## Boundaries

The package supports first- and third-person control; installed edition content determines available perspectives. It does not supply a complete game's levels, animation production, multiplayer transport, or AI decisions. Use native Unity tooling for general scene and package management. Do not install paid add-ons or migrate an existing project as an incidental setup step.
