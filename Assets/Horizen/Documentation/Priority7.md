# Priority 7 — Camera, input, physics, animation and Timeline

Extends Stage 9 using the supplied Priority 6 archive. Unity 6 native APIs are used; no package manifests or vendor assets are changed. All new interfaces expose Lua tables, never raw Unity CLR objects. Native UCC and network-object mutation restrictions remain in force.

## Input profiles and local users

`Input.getDevices()` returns device IDs, layouts and display names. IDs are runtime-local, not persistent identities. `Input.listProfiles()` and `Input.deleteProfile(name)` use game-isolated atomic records in `input-profiles`. An action context supports `saveProfile(name)` and `loadProfile(name)`, using the existing versioned checksummed storage and binding GUID layout fingerprint. A profile is applied only to the exact layout; invalid overrides are rolled back. A changed action asset, including newly generated composite IDs, requires a new profile. Profile payloads are subject to the existing Lua data codec string limit. No arbitrary file paths are exposed.

```lua
local input = await(Input.load("input/horizen-sample", owner))
input:setBinding("Gameplay/Jump", 0, "<Keyboard>/j")
input:saveProfile("player1")
input:resetBindings()
input:loadProfile("player1")
```

`input:addComposite(action, kind, parts)` supports 1DAxis (negative, positive), 2DVector (up, down, left, right), 3DVector (up, down, left, right, forward, backward) on disabled, unpaired standalone clones. All parts are validated before construction. For independently paired contexts, call `input:createUser()` on a disabled standalone clone, then `input:pairDevice(deviceId)` and `input:unpairDevice(deviceId)`. Existing local PlayerInput handles can pair and unpair devices directly. A device already paired with a different InputUser is rejected. Standalone users are removed on context disposal. Native PlayerInput may still apply its own auto-switching policies. This is local input isolation, not automatic network-avatar assignment or network input replication. Games select control schemes and split-screen layouts explicitly; automatic control-scheme matching is not added.

## Camera

`camera.camera:configureView({viewport={x=0,y=0,width=0.5,height=1}, clearFlags="SolidColor",background="#202030",depth=1,targetDisplay=0,allowHDR=true,allowMSAA=true})` validates all settings before mutation. `fovDamping` is supported on initialized native UCC views. Existing perspective and field-of-view operations are preserved. Generic view configuration is local only.

`camera.camera:setStack({overlay1,overlay2})`, `getStack()` and `clearStack()` manage a URP camera stack. This optional adapter resolves only the known public UniversalAdditionalCameraData type and properties. Cameras must be engine-owned, registered and have authored URP additional camera data; base must already be active, and overlays must be generic cameras. Existing unmanaged stacks are not overwritten. Overlay render modes, enabled states and listener states are restored on stack removal or base switch. Unsupported pipelines/renderers fail explicitly. URP renderer compatibility, XR, split-screen rendering and IL2CPP qualification require target-project testing. No URP package is installed by this ZIP.

## Physics2D and native joints

All vectors are plain `{x,y}` tables. Query APIs: `raycast(origin,direction,distance[,mask,includeTriggers])`, `raycastAll`, `linecast(start,end[,mask,includeTriggers])`, `circleCast(origin,radius,direction,distance[,mask,includeTriggers])`, `boxCast(origin,size,angle,direction,distance[,mask,includeTriggers])`, `capsuleCast(origin,size,directionType,angle,direction,distance[,mask,includeTriggers])`, `overlapCircle`, `overlapBox`, `overlapCapsule`, `syncTransforms`, `getGravity`. Results are bounded at 256; casts report nearest hit or a sorted list for raycastAll. Hits return entity/body handles and point, normal, distance.

```lua
local a = Entity.create({position=Vector3.new(0,2,0)}, owner)
local body = Physics2D.createBody(a,{mass=2,gravityScale=1})
local collider = Physics2D.addCollider(a,"circle",{radius=0.5})
body:addForce({x=1,y=0},"Impulse")
```

`Physics2D.getBody` wraps an existing root Rigidbody2D; body methods include position, velocity, rotation, angular velocity, mass, body type, velocity/torque/force, gravity scale, kinematic movement, sleep/wake. Body creation supports Dynamic/Kinematic/Static, mass and damping. Collider construction supports circle, box and capsule with offset and trigger. Joint construction requires existing bodies and compatible entity ownership; connected bodies must share the Unity scene. 2D types: fixed, hinge, distance, spring. 3D types: fixed, hinge, spring, configurable (uniform linear and angular motion modes). Options include connected entity (nil means world), anchor, connectedAnchor, breakForce, breakTorque, collision; applicable distance/spring/damping and 3D axis. Joint/collider handles provide `isAlive()` and `remove()`. Joint ownership tracks both endpoints. Native breakage and engine destruction invalidate handles. Arbitrary joint drive configuration, articulation bodies and advanced 2D materials remain outstanding.

## Local physics worlds

```lua
local world = Physics.createWorld("2D", owner)
local object = world.createEntity("Test body")
local body = Physics2D.createBody(object,{gravityScale=0})
world.step(0.02)
local hits = world.overlapCircle({x=0,y=0},5)
world.close()
```

`Physics.createWorld("3D"[,scope])` also supports a manually simulated native PhysicsScene and `raycastAll`. These worlds own newly created root entities, never move existing characters or network objects. No default-scene simulation mode is modified. Up to eight worlds including pending unloads; step capped at 0.1 seconds. Direct and cloud networking startup is blocked while local worlds or their unload operations exist; `Physics.hasLocalWorlds()` exposes this condition. Worlds are offline Play Mode only, and should be closed before map transitions. Global queries still target default physics scenes. This is not a cross-scene prediction/reconciliation engine.

## Animation Playables and Avatar retargeting

```lua
local anim = Entity.create({}, owner)
anim:addComponent("animator")
local mixer = await(Animation.createMixer(anim,{
    clips={"animation/horizen-sample-idle","animation/horizen-sample-run"}, manual=true
}))
mixer:setWeight(0,0.2)
mixer:setWeight(1,0.8)
mixer:play()
mixer:evaluate(0.02)
mixer:close()
```

Mixers use native AnimationClipPlayable, AnimationMixerPlayable and AnimationPlayableOutput. They support 1–16 nonlegacy clips; clip indices are zero-based. Methods: play, pause, isPlaying, setWeight/getWeight, setTime/getTime, setSpeed, evaluate (manual only), close. Mixers require an owned generic Animator with no existing controller or bound graph. `Animation.bindAvatar(entity,address[,path])` binds a valid authored Addressable Avatar, supports native humanoid retargeting via Unity's Animator and returns an isHuman/close handle. Close Playables before releasing the Avatar. This is not arbitrary rig remapping or runtime AnimatorController state-machine generation. The game must provide a compatible authored Avatar and clips. Scope disposal restores Avatar and releases graphs before leases. Arbitrary animation jobs, blend trees and UCC controller replacement remain outstanding.

## Timeline

`Timeline.create(entity,address)` loads an Addressable PlayableAsset and creates a dedicated PlayableDirector on an owned generic entity. `getOutputs()` reports zero-based output indices, names and target types. `bind(index,targetEntity)` accepts known GameObject, Animator or AudioSource targets; bind only before playback or after stop. Director uses manual time, with play/pause/resume/stop, seek(seconds), evaluate(delta), getTime/getDuration/getState and close. Target scope teardown stops playback. Trusted authored Timeline assets can be loaded without a direct Timeline assembly dependency. Track authoring, SignalReceiver integration, arbitrary exposed references and complete Timeline binding coverage remain outstanding. Sample fixture is a minimal native PlayableAsset, not a multi-track TimelineAsset.

## Qualification

Run **Horizen > Setup Sample Game**, rebuild Addressables, then run EditMode and PlayMode tests. `PrioritySevenRuntimeTests` covers two-VM profile persistence, schema mismatch, composite construction, viewport validation, native 2D query and joint cleanup. `PrioritySevenGameplayTests` exercises isolated physics, clip mixing, director lifecycle and resource release. Additional device hotplug, multiple controller, URP stacking, authored Timeline, humanoid retargeting, multiplayer readiness and IL2CPP qualification are required. Only structural and archive validation was possible in the delivery environment; compilation and Unity Test Runner were not executed.
