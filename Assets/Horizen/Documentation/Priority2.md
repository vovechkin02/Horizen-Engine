# Priority 2 — Dynamic items, weapons, combat and presentation

Version 0.19.2, based on 0.19.1. All code and assets remain under Assets/Horizen. Existing Unity metadata and all earlier stage APIs are retained. The native Opsive ItemBuilder and its runtime module groups are used, not a parallel weapon, health or ammunition simulation. Source contracts were inspected in the repository's `Packages/com.opsive.ultimatecharactercontroller/Runtime/Utility/Builders/ItemBuilder.cs`, `Items/Actions`, `Items/CharacterItem.cs`, `Inventory/InventoryBase.cs`, `Objects/CharacterAssist/ItemPickupBase.cs`, and `Traits/AttributeManager.cs`.

## Dynamic action recipes

`await(Item.create(character, options))` or `await(character.inventory:createItem(options))` builds native action components before CharacterItem initialization. The definition must be owned by the inventory and have no prebuilt CharacterItem prefab. Use `inventory:add` for prebuilt items. Construction is restricted to engine-owned, initialized offline UCC characters with compatible slot and look source. A recipe can contain up to eight actions; action IDs are zero-based in recipe order. Use the native matching Use, Reload, Aim and Block abilities. Native use success is not guaranteed by construction alone.

```lua
local ammo = await(character.inventory:loadDefinition("items/definitions/rifle-ammo"))
local rifle = Item.createDefinition(character, {id=9002,name="ProjectileRifle",capacity=1})
local built = await(Item.create(character, {
    definition=rifle, slot=0, model="models/rifle-fp", firstPerson=true,
    thirdPersonModel="models/rifle-tp", invisibleMaterial="materials/invisible",
    actions={{type="Shootable",ammo=ammo,clipSize=20,projectile="projectiles/bolt",
              speed=45,damage=20,spread=1,automatic=false,useRate=0.2}}
}))
```

| Type | Native modules/configuration | Additional recipe fields |
|---|---|---|
| Shootable (hitscan) | HitscanShooter, ItemAmmo, SimpleClip, GenericReloader, native impact | ammo (required), clipSize, range, spread, automatic |
| Shootable (projectile) | ProjectileShooter, SpawnProjectile, same clip/ammo/reload, native impact | projectile (Addressable prefab with root UCC Projectile and Collider), speed, spread |
| Melee | SimpleAttack, SphereOverlapCollision, GenericMeleeImpactModule | radius, offset (local character coordinates), singleHit, automatic |
| Throwable | ProjectileThrower, SpawnProjectile, native ItemAmmo and SimpleReequipper | projectile (native TrajectoryObject and Collider), velocity (Vector3), damage for native projectile impact |
| Magic | SimpleCaster, PhysicsCast raycast, GenericMagicImpactModule | range, damage |
| Shield | Native ShieldAction, ShieldCollider, Durability attribute | absorption (0–1), requireAim, absorbExplosions; install Block ability before construction |
| Usable | Native battery-powered light-toggle action | native default battery and light configuration |

Common fields: `type`, `name`, `useRate`, `timed`, `damage`, `point` (visual-relative transform path; default FirePoint if present, otherwise visual root). Some fields only apply to the relevant action. Timed mode disables supported native animation event waits; authored animation and module prerequisites remain the game's responsibility. Projectile lifetime and collision settings come from the authored native projectile prefab. Grenade explosion/fuse, complex magic casting, hitbox-based melee, custom attachment effects, ammo consumption configurations and full module construction are not all implemented by these recipes. The `Usable` recipe is a flashlight, not an arbitrary custom usable action. All current native action types have a construction path but complete native module parity is not claimed.

`modules={{group="ShootableShooterModule",index=0,properties={Spread=2}}}` patches allowlisted properties of a builder-created module before initialization. The group name is the module group's native base type name, index is zero-based. Values are copied before asynchronous loading; the properties are validated before writing. Enabling/disabling arbitrary modules, changing native clip capacity after initialization, arbitrary CLR reflection and replacing modules on an already initialized item are not supported. The configured property list includes projectile speed, spread, melee sphere geometry, casting range, selected delays and layer masks. `combat:getItemActions(definition,slot)` and `combat:getItemModules(definition,slot,actionId)` work without equipping the item. `combat:configureItemModule(definition,slot,actionId,groupId,moduleId,properties)` requires idle state and validates all properties before applying with best-effort rollback. Existing `combat:setDamage` now edits native SimpleDamage effects across shootable, melee, throwable and magic modules.

## Presentation

The original `model`, `animator`, `firstPerson`, `invisibleMaterial` fields remain supported. For dual perspective set `firstPerson=true`, supply `thirdPersonModel` and optionally `thirdPersonAnimator`. Both perspectives need unique matching slots and first-person arms/base objects where applicable. Third-person support depends on the installed UCC configuration. Visual prefabs must not contain a native character, item, pickup, projectile or network hierarchy. `attachments` accepts up to 16 `{prefab,path,perspective,position,rotation,scale}` entries. Perspective is `first`, `third` or `both` (default). Each attachment is instantiated beneath the cloned perspective visual; no shared prefab asset is changed. Mount paths are relative to the respective cloned visual. Attachments are presentation only, not native modification modules that alter weapon logic. Existing multi-model ambiguous slot layouts remain prefab-backed.

## Inventory and world ownership

- `inventory:getCategories()` lists existing native category IDs and names. Runtime definition creation accepts `categories={...}` (existing categories only) in addition to the original `category` field. `inventory:getDefinitionInfo(definition)` returns a portable descriptive snapshot with id, name, capacity, categories, local status and prefab count. Runtime definitions remain character-local and are not added to shared assets.
- `inventory:getNearbyPickups([radius])` discovers native ItemPickup objects through a bounded 3D physics query; `inventory:pickupNearest([radius])` collects the nearest compatible pickup; `inventory:pickupWorld(entity[,radius])` collects a specific registered entity with a native ItemPickup on its root. Radius defaults to 3, range 0.1–10. It validates canonical definitions, compatible prefab slots, available capacity, proximity and offline authority, then invokes UCC DoItemPickup. Returns actual positive quantity deltas or nil. Native trigger interactions can still occur independently. Pickups configured to consume even with insufficient inventory capacity are rejected by explicit collection. Pooled objects are not returned as durable Lua handles. Explicit collection checks capacity but cannot guarantee transaction rollback for arbitrary vendor callbacks; it is not a multiplayer or security authority protocol.
- `inventory:transferEquipmentTo(other,definition)` handles canonical, single-prefab, single-capacity, unequipped, action-free equipment by recreating the prefab on the destination and removing it from the source. Both characters must be idle, compatible and offline. It rejects action-bearing equipment to avoid silently losing magazine, durability and other live state. The previous plain-stack `transferTo` remains unchanged. Exact native physical object transfer and stateful weapon transfer are outstanding.
- Addressable native projectile, configured drop prefab and constructed-character item collection leases are retained in a bounded game-wide scope (256 distinct address/type pairs) rather than released with the source character, because native pooled objects may outlive that character. This covers explicitly loaded assets, not every external prefab pool. The leases are released at VM shutdown; vendor pool flushing and cross-VM pool ownership remain unqualified. Character-local definitions and generated items without a shared recreation recipe remain prohibited from explicit native world drops. Use canonical prebuilt items for world drops. This is not network/persistent dynamic item identity support.

## Qualification

Run **Horizen > Setup Sample Game** to generate/register `prefabs/priority-two-arms`, `prefabs/priority-two-item`, and `prefabs/priority-two-projectile` under Assets/Horizen. Run `PriorityTwoRuntimeTests` and `PriorityTwoInventoryTests`, then the existing inventory and combat suites. The new PlayMode test constructs native projectile/melee/magic actions, inspects their module groups and validates an invalid throwable recipe. Native firing, reloading, collisions, shield blocking, throwable activation, dual perspective, visual attachments, pickup/drop and pool behavior should be tested with fully authored compatible models and abilities. No Unity compiler or runtime is available in the delivery environment; only static checks and Lua syntax verification are performed. Verify IL2CPP stripping and vendor package compatibility in Unity.

## Remaining Priority 2 gaps

Full Item Manager parity (all module classes/asset bindings, runtime authoring of arbitrary actions and effects), full projectile prefab generation, complex hitbox and combo configuration, grenade explosion/fuse/tactical modules, magic continuous casts and custom effects, shield/battery configuration, stateful physical transfer, dynamic shared/network item definitions, safe native death-drop recreation and vendor pool cleanup across game VM restarts remain outstanding. Runtime category creation/removal remains restricted because existing ItemSetManager groups are initialized from shared collections. Earlier stage limitations remain; Stage 20 has not begun.
