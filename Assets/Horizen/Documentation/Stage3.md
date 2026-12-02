# Stage 3 — entities, components, lifecycle and events

Horizen 0.3.0 retains the Stage 1 and Stage 2 entry point, manifest, asset and scheduler contracts. The versioned manifest accepts engine versions 0.1.0, 0.2.0 and 0.3.0. This stage introduces native scene objects without exposing raw CLR or Unity userdata.

## Entity API

```lua
local e = Entity.create({name = "Pickup", active = false,
    position = Vector3.new(1, 2, 3), rotation = Quaternion.identity()})
local collider = e:addComponent("boxCollider")
collider:setTrigger(true)
await(e:addScript("health_pickup", {amount = 25}))
e:setActive(true)
```

| Function | Contract |
|---|---|
| `Entity.create(options?, scope?)` | Create and configure a native GameObject, initially inactive; final activation defaults to true. |
| `Entity.spawn(address, options?, scope?)` | Awaitable Addressables instantiation, configured and registered as an entity. Preserves prefab active state unless overridden. Unity prefab Awake/OnEnable may already have run. |
| `Entity.fromInstance(assetHandle, scope?)` | Transfer an existing `Assets.instantiate` instance lease into an entity's scope; avoid releasing that asset separately. |
| `Entity.find(id)` | Registry lookup by stable per-runtime numeric ID. |
| `Entity.findByName(name)` | Registry name lookup, falling back to active native scene objects by name/path. Native lookup returns a borrowed handle; inactive unregistered objects are not discoverable. |
| `Entity.getAll()` | All currently live registered entities. |
| `Entity.exists(handle)`, `Entity.destroy(handle)` | Lifetime query and idempotent destruction request. |
| `Entity.attachScript(entity, moduleName, definition, config?)` | Synchronous attachment of a loaded Lua module table. |
| `Entity.addScript(entity, moduleName, config?, scope?)` | Awaitable module-name attachment using the Stage 2 module loader. Same as `entity:addScript(...)`. Scope controls the loading task; the entity owns the attached script. |

Options: `name`, `active`, `position`, `rotation`, `scale`, `parent`. Entity operations default to the current task or callback scope, otherwise game scope. The engine host cannot be registered. Entity handles are opaque by table identity; `id` is informational, `getId()` is authoritative. Stale handles allow `isAlive()` and `getId()` but cannot change the object. IDs are local to the runtime, not persistent save or network identifiers.

Entity methods: `getId`, `isAlive`, `getName`, `setName`, `isActive`, `isActiveSelf`, `setActive`, `destroy`, `getPosition`, `setPosition`, `getLocalPosition`, `setLocalPosition`, `getRotation`, `setRotation`, `getLocalRotation`, `setLocalRotation`, `getScale`, `setScale`, `getForward`, `getRight`, `getUp`, `translate`, `rotate`, `lookAt`, `getParent`, `setParent`, `getChildren`, `addComponent`, `getComponent`, `hasComponent`, `addScript`, `removeScript`, `on`, `once`, `off`, `emit`. `Transform` exposes the same transform operations with the entity as first argument. Translate and rotate take an optional world-space boolean (default local); setParent takes an optional world-position-stays boolean (default true) and nil detaches. Cycles are rejected. Native hierarchy parenting does not transfer lifetime ownership. Destruction of a parent invalidates registered descendants. Borrowed native entities survive ordinary scope shutdown; explicit destroy requests destroy them. Scope destruction invalidates handles and releases leases/tasks immediately; native objects and teardown callbacks are reconciled at the next lifecycle phase (or game shutdown).

`Vector3.new(x,y,z)`, `zero`, `add`, `subtract`, `scale`, `dot`, `cross`, `magnitude`, `normalize`; `Quaternion.new(x,y,z,w)`, `identity`, `euler(vector)`, `multiply`. Values are plain Lua coordinate tables; use functions rather than arithmetic operators. Inputs must be finite, quaternions are normalized.

## Native components

`Component.add(entity, type)`, `Component.get(entity, type)`, `Component.has(entity, type)` or equivalent entity methods. One component per registered type can be added through Lua. Handles support `isAlive`, `getProperty`, `setProperty`, `remove`, and collider convenience `setTrigger`. Handles alias the same native component; removal invalidates aliases immediately, while Unity may defer physical destruction. No unrestricted reflection.

| Type | Supported properties |
|---|---|
| boxCollider | enabled, isTrigger, center, size |
| sphereCollider | enabled, isTrigger, center, radius |
| capsuleCollider | enabled, isTrigger, center, radius, height, direction |
| rigidbody | mass, useGravity, isKinematic, velocity, angularVelocity |
| light | enabled, intensity |
| camera | enabled, fieldOfView |
| audioSource | enabled, volume |
| animator | enabled |
| meshRenderer | enabled |
| meshFilter | presence/removal only |

This is the initial allowlist. Full physics, rendering, camera, input and UCC APIs are later stages.

## Lua components

A module returns a definition table of optional functions. Each attachment has a new `self` table with `entity` and `config`; store instance state on `self`, not module globals. Config tables are passed by reference, so callers should supply a separate table when mutable configuration is required. Module name resolution follows `require` and `Modules.load`; e.g. `Characters.pickup` maps to `scripts/Characters/pickup`. Attach dynamically to created entities or to existing objects found by name; no inspector authoring component is introduced yet.

```lua
local Pickup = {}
function Pickup.awake(self)
    self.amount = self.config.amount or 25
    self.count = 0
end
function Pickup.start(self)
    self.entity:getComponent("boxCollider"):setTrigger(true)
end
function Pickup.onTriggerEnter(self, other)
    if other ~= nil then
        self.count = self.count + 1
        Events.emit("pickup", {entity = other, amount = self.amount})
        self.entity:destroy()
    end
end
return Pickup
```

Callbacks: `awake(self)`, `onEnable(self)`, `start(self)`, `update(self,dt)`, `fixedUpdate(self,dt)`, `lateUpdate(self,dt)`, `onDisable(self)`, `onDestroy(self)`, `onTriggerEnter/Stay/Exit(self,other)`, `onCollisionEnter/Stay/Exit(self,event)`, `onAnimationEvent(self,value)`. The 3D collision payload contains `other`, `relativeVelocity` and optional first contact `point`. Trigger other is an entity handle or nil if no longer valid. `EntityRelay.HorizenAnimationEvent(string)` is the native animation-event receiver. Network lifecycle callbacks are deferred to the networking stages.

Callbacks begin after application main completes. Lifecycle is reconciled at the start of each engine phase: awake once (including inactive attachments), enable when active, start once before first active phase, then phase callback. Multiple activation changes between phases collapse to the resulting state. Native collision/trigger/animation notifications are queued, never call Lua reentrantly, and are delivered during update only while the script is active. `Component.setScriptEnabled(token, bool)`, `Component.removeScript(token)`, `Component.getScriptState(token)` manage attachments. Removal invokes disable (if active) and destroy (if awakened) once. Teardown callbacks may log or update Lua state, but must not use destroyed entity handles or create resources in a closed scope. All callbacks are synchronous and instruction-budgeted; use `Task.start` for asynchronous work. Script callbacks inherit the component scope, canceled at removal. Regular lifecycle errors fault the application; teardown errors are logged while cleanup continues.

## Events

`Events.on(name, callback, scope?)`, `Events.once`, `Events.off(token)`, `Events.emit(name, payload?)`. Entity-local variants are `entity:on/once/off/emit`. Local listeners are tied to both caller scope and entity scope. Dispatch is deferred to update; recipients are captured at emission, called in registration order, and skipped if removed/closed. Events emitted during delivery wait for the next update. Payloads are Lua values by reference, not network messages or immutable copies. The event queue is bounded at 1024, subscriptions at 1024; the native notification queue is bounded at 2048. Queue overflow faults rather than silently dropping events. Destroyed entities, removed components and closed scopes cancel subscriptions and tasks.

## Scope and exclusions

No Unity packages or project settings are shipped in the archive. The explicit editor setup command still modifies Unity-generated Addressables and build settings as in Stage 2. Unity scene switching, authored inspector Lua components, save/load, UCC, AI, networking, comprehensive component APIs, 2D physics and network lifecycle are not implemented in Stage 3. All native component and engine code must be qualified using Unity 6000.6.11f1 and the repository's dependencies.
