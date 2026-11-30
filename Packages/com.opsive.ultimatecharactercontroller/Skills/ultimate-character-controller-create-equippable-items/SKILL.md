---
name: "ultimate-character-controller-create-equippable-items"
description: "Use this skill whenever the user asks to 'give my character a weapon', 'make this object equippable', 'add a starting item', or fix an item that will not equip in Ultimate Character Controller. Covers built-in item definitions, collections, slots, Character Item prefabs, action templates, and inventory equip checks. Do NOT use for character construction (see ultimate-character-controller-build-character) or custom weapon-module development. When in doubt whether an equippable-item request could involve Ultimate Character Controller, use this skill — Prerequisites shows how to confirm the asset is installed."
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

# Create Equippable Items

Create a reusable Character Item and connect its definition, perspective objects, inventory loadout, and item-set rule. Prove that the item equips before extending its gameplay actions.

## When to use this skill

- 'Let my character hold this model.'
- 'Give the player this rifle when the scene starts.'
- 'My item is in the inventory but will not equip.'

Not for:
- Basic player construction: [build-character](../ultimate-character-controller-build-character/SKILL.md).
- Input mapping alone: [configure-input](../ultimate-character-controller-configure-input/SKILL.md).
- Ultimate Inventory System integration or authoring a complete custom combat system.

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

- Use a working character with item support: Inventory, Item Set Manager, the intended Item Collection/rule, and matching Character Item Slots.
- Choose a known-compatible Animator Controller and item animation identity. An Animator Item ID selects existing animation logic; it does not generate clips or states.
- Supply scene instances of visible models for Item Manager. For action-template work, supply a working Character Item with compatible actions and animation.
- Use a fresh project-owned directory for a new Item Collection: its creation also creates a derived-name rule asset and can replace an asset at that rule path.

## Quick start

1. Open Tools > Opsive > Ultimate Character Controller > Item Type Manager. Select the character's Item Collection. If none exists, Create one in a fresh folder, then configure the character's item support using that collection and its generated Individual Item Set Rule.
2. In Item Types, enter a unique item name and use the add control. Verify the new Item Type belongs to the intended collection and category; the built-in capacity default is int.MaxValue, not one.
3. Place the visible model in the scene. Open Tools > Opsive > Ultimate Character Controller > Item Manager, assign Item, enter Name, leave Character empty, and assign the new Item Definition. Expect Slot ID to be available for the prefab route.
4. Choose Slot ID = 0 for a matching slot, enable the needed perspective, and assign its visible model. Disable unused perspectives. Retain Add Item Prefab to Item Definition; set Animator Item ID to an identity supported by the character's controller.
5. For a simple held prop, leave Actions empty. For gameplay use, choose a verified action template or configure an action as described below. Build Item and save the prefab in the project's item folder.
6. Confirm the Item Type's Prefabs references the new prefab once. On Inventory, put one of this definition first in Default Loadout and set Loadout Equip's Option to FirstLoadoutItem.
7. Verify the Item Set Manager has the same collection and a rule that accepts this definition/category and slot. Save and enter Play Mode. Expect one active Character Item in slot 0 with the new definition and a visible held model.

## Workflows

### Workflow: Create the inventory prerequisites

**Goal:** Prepare definitions and valid item sets before building the item.

**Steps:**
1. Use Item Type Manager's Create action only in a fresh destination. Record the generated collection and companion Individual Item Set Rule paths.
2. Add the item through Item Types. Select its category in the manager so the rule group's filtering can include it.
3. Use Character Manager to enable Items, assign Item Collection and Item Set Rule, and configure the needed slots. For first- and third-person representations of the same held item, use matching slot IDs.
4. Update the character and inspect its Inventory, Item Set Manager, and Item Abilities. Preserve existing groups and rules; add the new content to the intended group.
5. Confirm a rule permits the chosen item. Individual Item Set Rule generates single-item sets and supports exceptions; use an explicit Item Type Item Set Rule when a particular combination is required.

**Expected result:** The character can generate a valid item set for the new definition and slot.

### Workflow: Build an item from a working action template

**Goal:** Reuse verified weapon behavior while preserving the original.

**Steps:**
1. Start with the Quick start prefab route and a working item template supplied with the project or sample.
2. Assign Action Template. Inspect the resulting actions and resolve the Reference Resolver's unmapped references against the new item and character layout.
3. Use the template's compatible Animator Item ID, controllers, and required assets. Check ammunition, clip/reload configuration, impact behavior, and perspective-specific references for the selected action.
4. Save to a new prefab and register it on the new Item Type. Add that definition to the loadout and any required ammunition definitions with an appropriate amount.
5. In Play Mode, prove equip first. Then exercise use and reload when supported, observing ammunition and action state changes.

**Expected result:** The new item equips and performs the inherited action without missing references; the original template is unchanged.

### Workflow: Diagnose equip failures

**Goal:** Find the broken connection instead of rebuilding the whole character.

**Steps:**
1. In Edit Mode, inspect Character Item's Item Definition, Slot ID, Animator Item ID, perspective components, and the Item Type's prefab list.
2. Confirm the character has the corresponding Character Item Slot and a compatible item-set rule. Check category filters and rule exceptions.
3. In Play Mode, inspect Inventory's amount for the definition and whether a valid item set was generated. A nonzero amount does not prove an item is equipped.
4. Inspect Equip Unequip in Item Abilities and the requested item's equip timing. If completion waits on animation events, verify the Animator supplies those events; use the configured timed trigger only when appropriate for the item's animation.
5. Observe the active item in the target slot, then verify the visible object's parent and local alignment.

**Expected result:** Identify and correct the definition, prefab, slot, rule, amount, or animation-timing failure with a targeted change.

## Verification

After initialization and equip completion in Play Mode, select the character root and run this Editor method body:

```csharp
if (!UnityEngine.Application.isPlaying) {
    throw new System.InvalidOperationException("Enter Play Mode and wait for equip.");
}
var selected = UnityEditor.Selection.activeGameObject;
var inventory = selected == null ? null :
    selected.GetComponent<Opsive.UltimateCharacterController.Inventory.InventoryBase>();
var item = inventory == null || inventory.SlotCount < 1 ? null :
    inventory.GetActiveCharacterItem(0);
UnityEngine.Debug.Log(item != null && item.ItemDefinition != null
    ? "PASS: slot 0 equipped " + item.ItemDefinition.name : "FAIL: slot 0 not equipped");
```

- Compare the logged definition with the requested definition; any other equipped item is a failure.
- Verify the saved prefab's Slot ID and Item Definition and exactly one registration in the intended Item Type's Prefabs.
- For action templates, verify concrete action components and required references; exercise the intended use/reload behavior rather than accepting equip alone.
- Confirm no new Console errors or missing scripts. Reopen the scene to verify saved loadout configuration.

## API quick reference

| Entry point | Type | What it does |
|---|---|---|
| `Opsive.UltimateCharacterController.Inventory.ItemCollection` | ScriptableObject | Stores the built-in item types and categories. |
| `Opsive.UltimateCharacterController.Inventory.ItemType.Prefabs` | Property | Lists Character Item prefabs spawned for the definition. |
| `Opsive.UltimateCharacterController.Items.CharacterItem` | Component | Stores item definition, slot, perspectives, and actions. |
| `Opsive.UltimateCharacterController.Inventory.Inventory.DefaultLoadout` | Property | Configures starting item identifiers and amounts. |
| `Opsive.UltimateCharacterController.Inventory.InventoryBase.GetActiveCharacterItem(int)` | Method | Returns the equipped item in a slot. |
| `Opsive.UltimateCharacterController.Inventory.InventoryBase.GetItemIdentifierAmount(Opsive.Shared.Inventory.IItemIdentifier, bool)` | Method | Returns inventory amount; includeExternalItems defaults to false. |

## Common issues

- Build Item rejects the model → a persistent prefab asset was assigned → instantiate it in the scene and use that instance.
- Item exists but cannot equip → missing slot, rule, amount, or Equip Unequip configuration → inspect each connection in the diagnosis workflow.
- Prefab appears twice → the definition registers duplicate prefabs or both prefab/on-character routes were used unintentionally → retain the intended single route.
- Item never completes equip → animation-event trigger is waiting for an absent event → align the timing configuration with the actual animation.
- Shootable action exists but cannot fire → starter action groups are incomplete or ammunition/references are absent → configure modules or use a verified template.
- Editing the new item changes an old one → shared definitions, presets, or prefabs were edited → duplicate the relevant project-owned asset and reassign it before tuning.

## Boundaries

Building an action component does not build a complete weapon. This skill covers the built-in Inventory, a held prop, and reuse of a working action template. It does not implement a custom shooting/reload module, generate weapon animations, configure dual wielding, or install Ultimate Inventory System.
