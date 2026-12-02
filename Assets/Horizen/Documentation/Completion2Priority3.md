# Completion pass 2 — Priority 3: inventory, item and combat construction

Version 0.19.13. Based on the supplied 0.19.12 archive. All changes are under `Assets/Horizen`. Native UCC InventoryBase, ItemBuilder, ActionModuleGroup, SimpleClip, ItemAmmo, AttributeManager and native action implementations remain the source of live state. No vendor package or project manifest changes.

## Portable definitions and recipes

`inventory:exportDefinitionRecipe(definition)` produces plain data containing native uint ID, name, capacity, local/canonical flag and category names. `inventory:importDefinitionRecipe(data)` validates a matching existing definition or creates a local ItemType using existing collection categories; it never changes the shared ItemCollection. Canonical entries must already be present in the receiving collection. The same portable local identity can be reconstructed independently on multiple offline characters. It is not one shared native asset or a network registry. Import definitions explicitly before reconstructing an item. Names, IDs, category sets and capacities must match.

`inventory:makeItemRecipe(options)` normalizes the existing `createItem` construction options and resolves item/ammo handles to numeric IDs. Schema 1 contains `options`, `definitions` (one entry for the item and each referenced ammo definition), and optional `state`. `inventory:validateItemRecipe(recipe)` checks schema, definition dependencies, slot, quantity, action and attachment fields and basic state envelope. It does not load Addressables or prove native construction compatibility. `await(inventory:createItemRecipe(recipe))` reconstructs via the same native builder and optionally restores validated state before commit. All generated items retain their detached recipe, including items created with the previous `Item.create` API. `inventory:exportItemRecipe(definition,slot[,includeState])` exports one owned generated slot; multiple slots under one definition are rejected to avoid attributing the entire native stack to each slot. Supported live module edits, use rate and simple damage edits are reflected in recipe exports. External vendor changes and unexposed native properties are not captured. Imported recipes are trusted game data, not authenticated network payloads.

```lua
local ammo = await(actor.inventory:loadDefinition('items/definitions/sample-supplies'))
local definition = actor.inventory:createDefinition({id=9001,name='Rifle',capacity=1})
local recipe = actor.inventory:makeItemRecipe({definition=definition,slot=0,
    model='prefabs/priority-two-item',actions={{type='Shootable',ammo=ammo,clipSize=20,ammoDrop='Nothing'}}})
await(actor.inventory:createItemRecipe(recipe))
local saved = actor.inventory:exportItemRecipe(definition,0,true)
Save.write('rifle',saved,1)
```

Import all entries in `saved.definitions` on a compatible character before creation. The source and destination must use compatible collection categories, native slots, perspectives and dependencies. Imported definitions have separate native object identity. Recipe state is deliberately separate from reserve inventory, other weapons, controller state and equip status.

## Expanded native construction

- Shootable `ammoDrop`: `Nothing`, `Clip`, `AmmoLeft`, `All`, using native ItemAmmo.DropOption. Reserve ammo is separate from clip data. Existing authored hitscan/projectile, reload and module patch options remain available.
- Melee `hitboxes`: 1–16 distinct relative paths to exactly one BoxCollider, SphereCollider or CapsuleCollider on each present cloned perspective visual. `hitboxDensity` is 1–8. This uses `RecipeHitboxCollision`, a native LerpedHitboxCollision subclass with perspective hitbox arrays. Without hitboxes, the original sphere-overlap collision path is unchanged. The author must supply compatible collider layers, weapon animation and native attack setup. Full hitbox metadata and combo sequencing remain separate.
- Magic `continuousCast=true` and `minCastDuration` (0.01–60 s) configure the native SimpleCaster continuous use type. The action still uses the existing native PhysicsCast and impact modules. Timing, animation and effect behavior require qualification.
- Shield/Usable `attributeMax`, `attributeValue` (positive, up to maximum) configure the builder-created Durability or Battery attribute after initialization. This does not change the authored initial-reset semantics or construct arbitrary attribute/modifier graphs.
- Added allowlisted native module fields DropOption, ContinuousCast, MinContinuousUseDuration, UseType, CastUpdateOnCast and Density. Existing safe typed property conversion and rollback apply. No arbitrary CLR reflection or native module replacement after initialization.

## Native idle state

`inventory:captureItemState(definition,slot)` and `inventory:restoreItemState(definition,slot,state)` operate on owned generated items on initialized offline characters. Schema 1 stores definition ID, slot, amount, ordered action IDs/types/module layout and enabled flags, native SimpleClip magazine capacity/count and ItemAmmo identity, and item-local attribute names, bounds and values. Validate the complete roster and bounds before mutation; rollback in reverse order on failure. `SimpleClip.SetClipRemaining` directly changes the native clip list without consuming reserve ammunition. It is an explicit trusted save/restore API, not a gameplay reload command. Only idle unequipped items are supported. Throwable/usable state, automatic/depleted attributes, arbitrary custom modules, equip animations, reload/cast continuation, cooldowns, per-round custom metadata and spawned native objects are not serialized. Melee/magic layout entries do not claim complete combat execution-state serialization.

## Equipment transfer

`await(source.inventory:transferRecipeTo(destination,definition,slot))` transfers one generated, single-capacity, single-slot, unequipped item. Import matching definitions on the destination first. The source remains intact while assets load. Construction rechecks the source recipe and idle state before committing, applies the native magazine/attribute state to the candidate, and then removes the source amount and valid item without removing associated reserve ammunition. Source/target character lifetimes cancel pending reconstruction. Source native object remains dormant in its character inventory; its magazine is emptied on successful transfer. Existing inventory reuse can revalidate that object later. A rollback attempts to restore source quantity and state; native callbacks can make rollback incomplete. Candidate failure attempts to remove the candidate and restore target reserve counts. Pool-retained dependencies remain intentionally retained under the previous play-session policy. The operation does not move the physical native item object, duplicate reserve ammo, transfer equip state or preserve live tasks.

Existing synchronous `transferEquipmentTo(destination,definition)` retains the action-free canonical prefab path and additionally supports a conservative subset of single-action native shootable authored weapons using SimpleClip/ItemAmmo. The destination must share the canonical ItemType and canonical stack-only ammo. The source/destination readable scalar module configuration, action layout and simple damage must match; enabled stateful presentation modules and unknown module classes are rejected. This does not certify equality of every unexposed native setting; use compatible trusted prefabs. Associated reserve quantities are not transferred. For stateful transfer the source item is kept dormant, not pooled immediately. Both paths require idle characters. No multiplayer mutations are introduced.

## Qualification

Run **Horizen > Setup Sample Game** and rebuild Addressables. New fixture `prefabs/completion-two-melee-hitbox` supplies a named Blade collider. Run `CompletionTwoPriorityThreeTests` and `CompletionTwoPriorityThreeInventoryTests`, plus the retained inventory, character, network and lifecycle tests. The PlayMode scenario covers cross-character definition identity, dependency validation, round-trip recipes, native magazine state restore/rejection, module edits, reserve conservation, generated transfer, failed reconstruction and native hitbox construction. Separately qualify authored magazine transfer, shield durability, battery limits, continuous magic, actual melee hits, native auto-equip events and IL2CPP in Unity. Only static source, Lua and archive validation were performed here.

## Remaining work

Shared native dynamic item definitions/categories, arbitrary native module construction, generated grenade/explosion prefabs and fuse configuration, full combos, custom magic effects, gameplay-modifying attachments, comprehensive live inventory persistence, exact transfer of native object identity, arbitrary authored equipment state and pooled projectile/death-drop recreation are still outstanding. Dynamic recipe networking belongs to later priorities. Stage 20 has not commenced.
