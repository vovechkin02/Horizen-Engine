# Stage 8 — Combat, health, attributes and character presentation

## Runtime contracts

All code is under Assets/Horizen and uses the repository's native UCC, MoonSharp and Addressables APIs. No third-party code or manifests changed. Character/weapon mutations remain offline-only pending the authority adapter. Handles and callback receivers are checked, and native events are queued through the existing Lua event bus. No separate health, weapon or ammunition simulation exists.

### Health and attributes

```lua
local npc = await(Character.create({
    controller = "ai", health = true,
    attributes = {
        {name = "Health", maximum = 100},
        {name = "Shield", maximum = 25},
        {name = "Energy", maximum = 60}
    },
    shieldAttribute = "Shield"
}))
await(Time.nextFrame())
npc.health:damage(30, {attacker = attacker, direction = Vector3.new(0, 0, 1), force = 3})
npc.health:heal(10)
npc.attributes:adjust("Energy", -5)
npc.attributes:configureAutoUpdate("Energy", "Increase", 1, 0.5, 2)
```

Custom native attributes are installed before Awake and start at their specified maximum. Health must exist by name when custom attributes and health are enabled. The native attribute manager is not mutated structurally after its name map initializes. A separate shield attribute may be selected during construction or through `health:setShieldAttribute(name)`. Direct health mutation and health/shield automatic updates are deliberately blocked; use native damage and heal to preserve death, respawn and shield semantics. Do not use generic attributes to resurrect a dead character.

`health`: `isAvailable`, `isAlive`, `get`, `getMaximum`, `getShield`, `getShieldMaximum`, `damage(amount[, options])`, `heal(amount)`, `kill`, `setInvincible`, `isInvincible`, `setShield`, `setShieldAttribute`, `setFallDamage`, `configureFallDamage(minHeight,minDamage,maxDamage,deathHeight)`.

`attributes`: `get(name)`, `getAll()`, `set(name,value)`, `adjust(name,delta)`, `configureAutoUpdate(name, mode, delay, interval, amount)`. Returned tables are snapshots. `respawn`: `configure(automatic,minDelay,maxDelay)`, `cancel()`, `now([position[,rotation]])` (dead characters only). Native damage, heal, death, respawn, attributeChanged and modelChanged events are delivered using `character:on(event,callback)`.

### Combat

For prebuilt weapons, equip them through the inventory and use the slot and native action ID. UCC's Use, Reload and Aim abilities control timing, input checks, ammunition usage and animation. A Lua call returns whether native ability activation succeeded, not whether a hit occurred. Wildcard abilities are rejected when another occupied slot would also be activated. Configure matching slot-specific abilities for dual-wielding. No direct forced fire or artificial ammo counters are used.

```lua
local weapon = npc.combat:getWeapon(0, 0)
Log.info("Clip: " .. weapon.clipRemaining .. "/" .. weapon.clipSize)
npc.combat:aim(true)
npc.combat:use(0, 0)
npc.combat:stopUse(0, 0)
npc.combat:reload(0, 0)
```

`combat`: `getActions(slot)`, `getAction(slot,id)`, `getWeapon(slot,id)`, `use(slot,id)`, `stopUse(slot,id)`, `reload(slot,id)`, `aim(enabled)`, `getModules(slot,id)`, `getModuleProperty(slot,id,group,module,name)`, `setModuleProperty(slot,id,group,module,name,value)`, `setUseRate(slot,id,seconds)`, `setDamage(slot,id,amount)`. Group/module IDs come from `getModules`, not array positions. Properties are allowlisted; active use/reload blocks changes. Magazine size and module enabled state are not writable at runtime. `setDamage` modifies existing native SimpleDamage impact actions only.

### Generated hitscan weapon

```lua
local ammo = await(npc.inventory:loadDefinition("items/definitions/rifle-ammo"))
await(npc.inventory:add(ammo, 90))
local rifle = Item.createDefinition(npc,{id=9001,name="RuntimeRifle",capacity=1})
local item = await(Item.create(npc, {
    definition=rifle, slot=0, animatorItemId=5,
    model="models/weapons/rifle", firstPerson=true,
    actions={{type="Shootable",name="Fire",ammo=ammo,clipSize=30,
              damage=25,range=100,spread=1,useRate=0.12,automatic=true,timed=true}}
}))
npc.inventory:createSet({name="Rifle",items={{slot=0,item=rifle}}})
npc.inventory:equipSet("Rifle",0,true)
```

Requires an owned character with initialized native inventory, matching first-person arm/base object and item slot (or a third-person slot and explicit invisible material), a valid look source and matching Use/Reload abilities. `ammo` is an existing canonical native definition or ID/name previously resolved by the inventory. `FirePoint` child of the cloned visual is used if present; otherwise the visual root is used. Construction configures the native hitscan shooter, clip, ammo, trigger and simple damage impact before item initialization; optional visual effects are disabled until authored assets are available. `timed=false` uses the native animation event configuration. Prebuilt native melee, shield, magic, throwable and usable items can be inspected and driven by their configured abilities; dynamic construction of those action types is explicitly rejected rather than returning incomplete actions. No projectile or attachment module authoring in this stage.

### Presentation

`models:getAll()`, `getActive()`, `setActive(name)` use existing native models. `await(models:setMaterial(relativeRendererPath,zeroBasedMaterialIndex,address))` assigns an Addressable material to the instance, retaining the lease until character teardown. `await(models:attach(prefabAddress,relativeTransformPath))` attaches a visual-only prefab as a scoped entity; destroy its entity handle to detach. `.` means active model root. Material replacement retains prior material leases for the life of the character, so avoid repeated unbounded replacements. `animation:isAvailable`, `getState`, `getBone(humanoidName)` (world position), `setParameter(name,value)`, `trigger(name)` support custom animator parameters with `Game_` prefix, leaving UCC-controlled animator parameters untouched. `ik:isAvailable`, `lookAt`, `clearLookAt`, `setLookWeights`, `setHandWeights`, `setTarget(goal,entityOrNil[,duration])` require existing native CharacterIK. `ragdoll:isAvailable`, `isActive`, `start`, `stop` drive an existing Ragdoll ability. Dynamic ragdoll rig construction, runtime controller/clip graph generation, cosmetics persistence and full editor parity are not implemented.

## Qualification

Run Horizen > Setup Sample Game, then EditMode and PlayMode tests. The sample checks native health, shields, attributes and scoped cleanup. `StageEightRuntimeTests` covers invalid attribute definitions; `CharacterHealthTests` covers health, shield, damage/healing events, death/respawn and stale receivers. For combat qualification use an existing native equipped weapon and a generated hitscan item with valid arm/slot assets, verify ammo use, clip reload, native hit damage, and inspect module values. Test with a humanoid animated model for IK and model switching. The delivered archive was not compiled or executed in Unity; no claim of successful native combat simulation is made. Unity player and IL2CPP qualification remain outstanding.
