# Stage 7 — Inventory, equipment and dynamic items

## Scope and implementation

Horizen uses the installed Opsive Ultimate Character Controller (UCC) inventory as the only authority for quantities, character items, and equipment. No separate Lua quantity store is introduced. The implementation is in `Runtime/Characters/Inventory`, is registered when a character is published, and uses the existing `AssetService`, `LuaScheduler`, `ResourceScope`, native event bus and entity lifetime. No third-party source is copied or modified.

Source baseline: [repository commit 3e710938](https://github.com/vovechkin02/Horizen-Engine/tree/3e71093811aadfde62387bc3ad0ce0365026dd20), `Packages/com.opsive.ultimatecharactercontroller/Runtime/Inventory/{InventoryBase,Inventory,ItemType,ItemCollection,ItemSetManager,ItemSetManagerBase,ItemSetGroup,ItemSet,ItemSetRule,ItemTypeItemSetRule}.cs`, `Runtime/Items/CharacterItem.cs`, `Runtime/Character/Abilities/Items/EquipUnequip.cs`, and `Runtime/Utility/Builders/ItemBuilder.cs`.

An inventory requires a UCC `InventoryBase`, `ItemSetManager`, initialized collection and rules. Use `Character.create` with `inventory = { collection = address, itemSetRule = address }`, or spawn/attach a compatible character. Wait for the character's first active Unity frame before configuring or equipping its items. All mutation is restricted to initialized, active, local/offline characters until the networking authority adapter is implemented.

## API conventions

- Inventory methods use colon syntax (`character.inventory:add(...)`). The global `Item` namespace uses dot syntax. All slots, group indices and item set indices use native zero-based indices; arrays returned to Lua use one-based indices. `-1` means any slot where documented.
- Item references are a collection item name, unsigned native ID, a previously registered Addressable address, or an opaque definition handle from the same character inventory. A handle is validated by table identity, not its displayed fields. Item and set query results are snapshots, not mutable native objects. An unknown string passed to an asynchronous add/pickup/load operation is treated as an Addressable item-definition key. Other operations require prior resolution.
- Asynchronous operations return scheduler tokens and require `await`. They complete on the main thread. Native return values report actual quantities (capacity, protected items and gameplay rules may limit results); equip returns whether a request was accepted, not whether animation is complete.
- Addressable ItemType assets must resolve to the same asset object used by the character's collection, not a clone with the same numeric ID. Ensure Addressables group dependencies avoid duplicate bundles. Typed `Assets.load(address, "itemDefinition")` is also supported. Runtime-created ItemTypes are character-local and not written into imported collections.

## Lua API

| Method | Result / behavior |
| --- | --- |
| `inventory:isAvailable()` | Whether the native adapter is usable. |
| `await(inventory:loadDefinition(address))` | Canonical item definition handle. |
| `inventory:getDefinition(item)`, `getDefinitions()` | Native definition descriptors (`id`, `name`, `capacity`). |
| `await(inventory:add(item, amount[, slot]))` | Actual quantity added, with native character item spawning where prefabs are configured. |
| `await(inventory:pickup(item, amount[, slot[, forceEquip]])` | Native pickup by identifier, with pickup notifications. Does not consume a world pickup object. |
| `inventory:remove(item, amount)` | Actual quantity removed. |
| `await(inventory:setAmount(item, amount))` | Actual resulting quantity. |
| `inventory:getAmount(item)`, `contains(item[, amount])`, `getItems()` | Native inventory queries. |
| `inventory:clear()` | Total removed, including non-physical stacks; respects native removal exceptions. |
| `inventory:drop(item, amount[, slot])` | `{removed, spawned}` using the native drop path; requires a configured drop prefab and a shared collection definition. `spawned` means an instance was returned synchronously. |
| `inventory:dropAll()` | Total removed by eligible native drops; character-local definitions are skipped. |
| `await(inventory:setDropPrefab(address))` | Configure a native `ItemPickup` prefab. |
| `inventory:transferTo(targetCharacter, item, amount)` | Transfer shared, non-physical collection items, respecting capacities and protected items. |
| `inventory:getSlotCount()`, `getSlots()` | Native slot count and equipped-item snapshots. |
| `inventory:getEquippedItem(slot)`, `getCharacterItem(item, slot)`, `getCharacterItems()` | Native physical item snapshots (`definition`, `id`, `name`, `amount`, `slot`, `animatorItemId`, `equipped`). |
| `inventory:equip(item[, group[, immediate]])`, `unequip(...)` | Request the native EquipUnequip ability for a valid set. |
| `inventory:unequipAll([immediate])` | Request unequip for all active groups. |
| `inventory:equipNext([group[, immediate]])`, `equipPrevious(...)` | Native valid item-set cycling. |
| `inventory:getGroups()`, `getSets([group])`, `getActiveSet([group])` | Native item set snapshots. `slots` is keyed by zero-based slot ID. |
| `inventory:equipSet(nameOrIndex[, group[, immediate]])` | Native named or indexed item set request. |
| `inventory:createSet({name, group?, items={{slot,item}, ...}})` | Construct a native exact-slot ItemTypeItemSetRule; UCC generates available item sets from the rule. |
| `await(inventory:addSetRule(address[, group]))` | Register an Addressable native rule. |
| `inventory:removeSetRule(key[, group])`, `removeSet(...)` | Remove a bridge-added inactive rule (retained asset lease until character destruction). |
| `inventory:setDefaultLoadout({{item,amount}, ...})`, `getDefaultLoadout()` | Configure and inspect the native default loadout. |
| `inventory:loadDefaultLoadout()` | Add configured amounts using native inventory operations; additive, not replacement. |
| `Item.createDefinition(character, options)` or `inventory:createDefinition(options)` | Create a character-local native ItemType. |
| `await(Item.create(character, options))` or `await(inventory:createItem(options))` | Construct a native CharacterItem using the existing definition and Addressable presentation. |

`createDefinition` options: `id` (nonzero uint, unique in this inventory and collection), `name`, `capacity` (default 1), `category` (existing collection category name, default first category). Definition IDs are not global across inventories; these definitions are intended for offline runtime content. The character owns their lifetime. Use a collection ItemType for transferable items.

`createItem` options: `definition` (resolved handle/name/ID without prebuilt item prefabs), `name` (defaults to definition name), `slot`, `animatorItemId` (default 0), `amount` (default 1), `model` (optional Addressable visual prefab), `animator` (optional Addressable runtime animator controller), `firstPerson` (default true), `invisibleMaterial` (required for a third-person visual). The presentation model must be visual-only. First-person model construction requires a matching native FirstPersonBaseObject and slot. Multiple matching slots are rejected; use an authored prefab for that configuration. For third-person construction, use the installed native support and compatible material/presentation. Dynamic creation is restricted to engine-owned characters. The shared asset is not modified to add a runtime prefab. This builds a CharacterItem shell; Stage 8 will configure actions, weapon modules, ammunition, damage, effects and combat.

Example:

```lua
local player = await(Character.create({
    controller = "ai",
    inventory = {
        collection = "items/collections/default",
        itemSetRule = "items/rules/default"
    }
}))
await(Time.nextFrame())
await(Time.nextFrame())
local inv = player.inventory
local ammunition = await(inv:loadDefinition("items/definitions/ammo"))
await(inv:add(ammunition, 30))
local tool = Item.createDefinition(player, {
    id = 9001, name = "RuntimeTool", capacity = 1
})
local built = await(Item.create(player, {definition = tool, slot = 0, animatorItemId = 5}))
inv:createSet({name = "Tools", items = {{slot = 0, item = tool}}})
inv:equipSet("Tools", 0, true)
```

## Events and ownership

`character:on("inventoryAmountChanged", callback)` receives `previousAmount` and `amount`, `definition`, `id` (when available), and `name`. `itemPickedUp` adds `pickedUp`. `itemAdded`, `itemRemoved`, `itemEquipped`, `itemUnequipped` receive item snapshots. Notifications use the bounded, deferred entity event queue rather than invoking Lua during native simulation. Subscriptions unregister on character scope disposal. Addressable definition, rule and visual leases are retained by the character. Cancelled pending loads close staging scopes. Construction attempts roll back acquired quantities and registered items on failure, but vendor callbacks and external side effects are not transactional.

## Qualification and outstanding work

- Setup Sample Game generates three Addressables and a native category under `Samples/Inventory`. The sample exercises quantities, capacity, runtime definitions, clear and default loadout. New EditMode/PlayMode tests cover API registration, identity, capacity, plain stack transfers, runtime items, item sets, equipment and scope teardown. Unity execution is required to qualify the vendor-dependent paths.
- Dynamic item action configuration, full dual-perspective/arms creation for items, arbitrary runtime collection and category editing, native physical pickup interaction, full physical-item transfer, dropping runtime-local definitions across character lifetimes, and persistent/networked item definitions are not complete. UCC pooling and world pickup lifetimes need further qualification; do not rely on dropped Addressable content outliving its owner until this is verified. Physical drop may be deferred or rejected by the native implementation; the return reports native amount removal and whether an immediate instance was returned. ItemSet rules may overlap, so use explicit named sets when exact selection is needed.
- Native UCC item/animator contracts and required item slots must already be supported by the character. The supplied repository has first-person support but not the full third-person controller. No changes to vendor packages, Unity project manifests, or network integration were made.
- Actual Unity compilation, Addressables Play Mode and standalone IL2CPP are unverified in this environment. Static checks are not evidence of native behavior. Run the Unity Test Runner and sample after installation.
