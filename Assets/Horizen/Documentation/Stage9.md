# Stage 9 — Camera, input, physics and animation

Horizen 0.9.0 implements the Stage 9 foundation of the original 20-stage plan. The implementation builds on Stage 8 and remains entirely under `Assets/Horizen`. It uses the installed Unity Input System and Opsive native camera/locomotion APIs, not Photon, Behavior Designer or a parallel simulation. Stage 10 remains NGO integration refactoring and Photon removal.

## Camera and possession

`Camera.create(options?, scope?)` returns a normal entity handle with a `camera` module. Options: `name`, `position`, `rotation`, `fieldOfView` (1–179), `active` (rendering, default true), `audioListener` (default false), `ucc` (default false), `playerInput` (default false), `viewTypes` (ordered installed native aliases, first initially selected). UCC creation requires Play Mode. Ordinary cameras can be created in EditMode tests. `await(Camera.spawn(address,scope?))` loads an Addressable camera prefab, clones it inactive, retains its lease, and activates the root. A native authored camera must have `InitCharacterOnAwake` disabled and no assigned character. `Camera.attach(entity)` registers an existing root camera with no preexisting native attachment. `Camera.getAll()`, `getActive()`, `setActive(entity)`, `getViewTypes()` enumerate and select registered cameras. The engine only switches rendering/audio on cameras registered to this runtime; it does not disable unrelated scene cameras. Use scene resource scopes to own level cameras.

```lua
local player = await(Character.create({controller = "player",
    model = "characters/player", input = "input/player"}))
await(Time.nextFrame())
await(Time.nextFrame())
local camera = Camera.create({ucc = true, playerInput = true,
    audioListener = true, viewTypes = {"firstPersonCombat", "firstPersonFreeLook"}})
Camera.possess(camera, player)
camera.camera:setFieldOfView(75)
camera.camera:setViewType("firstPersonFreeLook")
local controls = Input.forCharacter(player)
controls:setBinding("Gameplay/Jump", 0, "<Keyboard>/j")
```

`Camera.possess(camera,character)` and `camera.camera:possess(character)` require an initialized native player character with Unity PlayerInput, locomotion handler and compatible movement types, plus a UCC camera created with `playerInput=true`. Newly built active engine-owned player characters start with gameplay input disabled until explicitly possessed or enabled through `Input.setGameplayEnabled`. The previous possessed character's native input is disabled on release, including pending rebind/override cleanup; a native look-source event restores its original look source or a transform-based fallback. `Camera.getPossessed()`, `Camera.release()`, `camera.camera:getTarget()`, `detach()` expose lifetime. `camera.camera:follow(character)` attaches a native camera without a player-input handler, intended for following AI or Lua-controlled characters. The bridge attaches through `CameraController.Character`, not direct simulation calls. It rejects an unmanaged attached native camera. Both character and camera scopes own detachment. Possession is local and single-target, not split-screen or network authority. Converting an arbitrary NPC into a fully configured player at runtime is not included; use initialized player-capable characters. The `Input.overrideMovement` path is separate from player-to-AI conversion.

Camera methods:

| Method | Behavior |
|---|---|
| `activate`, `getFieldOfView`, `setFieldOfView` | Rendering selection, native view FOV where attached |
| `setClipPlanes(near,far)`, `setOrthographic(enabled,size)`, `setCullingMask(mask)` | Projection and rendering settings; orthographic generic cameras only |
| `worldToViewport(point)`, `viewportToWorld(point)`, `viewportRay(point)` | Unity projection and ray origin/direction |
| `follow(character)`, `possess(character)`, `detach`, `getTarget` | Native attachment and local control |
| `getViewTypes`, `getViewType`, `setViewType(name[,immediate])` | Select a view installed on that camera |
| `isFirstPerson`, `setPerspective(firstPerson[,immediate])` | Native perspective switch, validated against camera and character |
| `setAnchorOffset(vector)`, `zoom(enabled)`, `isZoomed` | Native anchor and zoom |
| `addPositionalForce`, `addRotationalForce` | Native camera spring/recoil requests |

Installed concrete first-person views are `firstPersonCombat`, `firstPersonFreeLook`, `firstPersonTransformLook`. Additional third-person aliases appear only when their corresponding types are installed. Smooth native transitions depend on the authored camera's native Transition view; generated cameras use immediate switching when no transition exists. Custom overlay/URP camera stacking, zoom-state preset assets and camera view property authoring beyond the listed settings remain dependent on authored prefabs. `camera:on("cameraViewChanged",fn)` receives `{view,active,firstPerson}`; `cameraZoomChanged` receives a boolean. Global `Events.on("camera.attached",fn)` receives the character. View and zoom events use the existing deferred event bus.

## Input

`await(Input.load(address[,scope]))` clones an Addressable `InputActionAsset` into a private resource-owned context; maps initially use the asset's normal disabled state. `Input.forCharacter(character)` wraps the character's actual `PlayerInput.actions` rather than a duplicate polling asset. The dynamic character factory clones its Addressable input asset for each newly built player, preserving independent binding overrides. For prebuilt/borrowed characters the actual PlayerInput asset is used; ensure authored instances do not share mutable action assets. Context handles use colon syntax and are stale after closure or asset replacement.

| Context method | Behavior |
|---|---|
| `isAlive`, `close` | Query and release |
| `getMaps`, `getActions(map)` | List names |
| `enableMap`, `disableMap`, `switchMap` | Native maps; player switch uses `PlayerInput.SwitchCurrentActionMap` |
| `read(action)`, `isPressed`, `wasPressed`, `wasReleased`, `wasPerformed` | Native sampled values and frame-edge states |
| `onAction(action,callback[,scope])`, `off(token)` | Scoped deferred events `{action,map,phase,value}` |
| `getBindings(action)` | Zero-based indices, original/effective paths, display names, composite flags |
| `setBinding(action,index,path)`, `resetBinding`, `resetBindings` | Binding override operations; no composite-root override |
| `exportBindings()`, `importBindings(json)` | Native binding-override JSON; caller can persist it in a later save system |
| `await(rebind(action,index[,timeout]))` | Native interactive rebinding, Escape cancellation, timeout and cleanup; restore previous binding on failure |

Use `Map/Action` names for unambiguous lookup. Values support scalar, boolean, Vector2, Vector3, quaternion and nil. `Input.setGameplayEnabled(character,bool)` enables/disables the actual player action maps and forwards the native UCC gameplay-input event. `Input.overrideMovement(character,horizontal,forward[,lookVector])` uses UCC's native override fields (axes in [-1,1]); `Input.clearOverride(character)` restores physical movement input. This does not inject operating-system events or replace UCC's camera look pipeline. Rebind cancellation and release clear overrides. Input events are dispatched in the normal game update once startup finishes, not from a native Input System callback. No automatic persistence, multiplayer device pairing, UI keyboard focus routing, custom composite creation or platform control schemes are implemented in this stage.

## Physics

`Physics.raycast(origin,direction,distance[,mask[,trigger]])` returns nil or `{entity,body,point,normal,distance}`. `raycastAll` returns a distance-sorted list. `linecast(start,end[,mask[,trigger]])`, `sphereCast(origin,radius,direction,distance[,mask[,trigger]])`, `capsuleCast(point1,point2,radius,direction,distance[,mask[,trigger]])`, `boxCast(center,halfExtents,direction,rotation,distance[,mask[,trigger]])` return a hit or nil. `overlapSphere`, `overlapBox`, `overlapCapsule` return `{entity,body,isTrigger}` per collider; `checkSphere`, `checkBox`, `checkCapsule` return booleans. Query masks default to Unity DefaultRaycastLayers and trigger mode defaults to `Ignore`; valid alternatives `Collide` and `UseGlobal`. Layer names are resolved with `Physics.getLayerMask(name,...)`. `Physics.getGravity()` and `Physics.syncTransforms()` expose global gravity read and explicit transform synchronization. Queries use the default Unity 3D physics scene. Multi-hit/overlap buffers cap results at 256 and report overflow; results wrap collider and attached-body objects through the existing entity registry, so different colliders on one object can produce repeated entity handles.

`Physics.getBody(entity)` returns a live checked rigidbody handle or nil. Queries: `getVelocity`, `getAngularVelocity`, `getPosition`, `getRotation`, `getMass`, `isKinematic`, `isSleeping`, `getPointVelocity`. Mutation: `setMass`, `setKinematic`, `setGravityEnabled`, `setDamping(linear,angular)`, `setVelocity`, `setAngularVelocity`, `addForce(vector[,mode])`, `addRelativeForce`, `addTorque`, `addForceAtPosition(force,point[,mode])`, `movePosition`, `moveRotation`, `sleep`, `wake`. Native force modes are `Force`, `Acceleration`, `Impulse`, `VelocityChange`. Force/velocity mutations require a dynamic body; MovePosition/Rotation require kinematic bodies. UCC character bodies cannot be mutated through this generic API: use `character.locomotion`. No custom physics simulation, 2D query API, isolated local physics scenes or joint authoring is included.

## Extended animation

`Animation.forEntity(entity[,relativePath])` resolves the Animator on that object (or a child path), returning an identity-checked handle or nil. Query methods: `getParameters`, `getParameter`, `getLayers`, `getState([layer])`, `getNextState([layer])`, `getClips`, `getSpeed`. State snapshots include hashes, normalized time, length, speed, multiplier, loop and transition status. Mutations: `setParameter(name,value)`, `trigger`, `resetTrigger`, `setSpeed`, `setLayerWeight`, `setRootMotion`, `play(fullStateName[,layer[,normalizedTime]])`, `crossFade(fullStateName,durationSeconds[,layer[,offsetSeconds]])`.

`await(animator:setController(address))` replaces a generic owned animator's native controller with an Addressable RuntimeAnimatorController; `await(animator:overrideClip(originalClipName,address))` creates an AnimatorOverrideController using an Addressable AnimationClip. `resetController()` restores the original and releases replacement resources. Override leases remain until reset or controller replacement. Native UCC animators are protected from direct controller/clip/state/root-motion/speed mutations. Only `Game_` custom parameters are writable on character animators. Stage 8's `character.animation` retains its original API and now also supports `getParameters`, `getParameter`, `getLayers`, `getStateInfo([layer])`, `getNextState`, `getClips`, `resetTrigger`; existing `getState()` remains the layer-zero hash for compatibility. UCC IK and ragdoll APIs remain in Stage 8. Full runtime graph/state-machine authoring, Timeline integration, animation retargeting and dynamic UCC controller changes are outstanding.

## Verification

Run **Horizen > Setup Sample Game** again. It creates and registers `input/horizen-sample`, `animation/horizen-sample-controller`, `animation/horizen-sample-run`, alongside prior samples. The main Lua sample exercises camera projection, a native physics raycast, independent input binding changes and scope closure. `StageNineRuntimeTests` covers generic camera validation, physics hits, body restrictions, isolated input clones and stale handles. `StageNineGameplayTests` adds native follow/view switching, two-player possession transfer and real Animator controller/clip loading. Run all EditMode and PlayMode suites in Unity, then standalone and IL2CPP qualification, including camera initialization and native view switching, interactive rebinding on physical devices, UCC input/cursor handling, animation transitions and scene unloads. These Unity tests have not been executed in the delivery environment. Structural validation does not guarantee compilation. No packages, project manifests or vendor sources have been modified.
