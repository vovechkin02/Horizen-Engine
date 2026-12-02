# Completion pass 2, Priority 7 — Camera, input, physics, animation (0.19.17)

Baseline: supplied 0.19.16 Priority 6 archive. Existing Unity GUIDs, the runtime assembly dependencies, and vendor packages are retained. The new APIs extend Stage 9 and the earlier Priority 7 implementation; they do not replace UCC's native controller or animator systems.

## Simultaneous screen cameras

```lua
local left = Camera.create({audioListener=true}, owner)
local right = Camera.create({active=false,audioListener=true}, owner)
Camera.setLayout({left,right}, "horizontal", 1)
assert(#Camera.getRendering() == 2)
left.camera:trackEntity(firstPlayer, {offset=Vector3.new(0,2,-4),aimOffset=Vector3.new(0,1,0)})
right.camera:trackEntity(secondPlayer, {offset=Vector3.new(0,2,-4)})
```

`Camera.setLayout(cameras,mode[,listener])` manages 2–4 active owned screen cameras targeting the same display. Modes: horizontal (side-by-side), vertical (top-to-bottom), grid (two columns). The audio index is one-based; 0 disables all managed listeners. The first camera remains the primary `Camera.getActive()` camera. `getRendering()` lists currently enabled registered cameras; `camera:isRendering()` and `getViewport()` inspect native state. `Camera.clearLayout()` restores prior viewport rectangles and primary-only rendering. Activation, member removal or invalidation exits the layout. A URP stack and a managed layout are mutually exclusive. Authored overlay cameras cannot be layout members. Unregistered cameras/listeners remain outside the manager.

`camera:trackEntity(entity,options)` tracks an entity's pose using local-space offset and aim offset; `stopTracking()` releases the reference. It is presentation-only, uses the engine's camera poll, and never attaches a native character look source. Do not combine it with Network.Control.attachCamera on the same camera. Native UCC camera possession remains single-camera: the vendor input/look-source lifecycle is unchanged. Independent generic cameras support local multiplayer presentation, but UCC camera-relative input, separate per-player native look sources and pointer focus require additional native integration. Render pipeline behavior, viewport clearing and XR need target qualification.

## Input construction and local player joins

```lua
local input = Input.create({maps={{name="Gameplay",actions={
    {name="Move",type="Value",bindings={"<Gamepad>/leftStick"},expectedControlType="Vector2"},
    {name="Jump",type="Button",bindings={"<Gamepad>/buttonSouth"}}
}}}}, owner)
input:createUser()
input:assignDevices({deviceId})
input:enableMap("Gameplay")
```

`Input.create` builds a private native InputActionAsset with 1–16 maps, 1–64 actions per map, and 0–32 direct bindings per action. Action types are Button, Value, PassThrough. Existing addComposite works while the context is entirely disabled and unpaired. Duplicate names (case-insensitive) and malformed layouts are rejected. Runtime-generated IDs are not stable across construction, so binding override profiles are only interchangeable for an identical GUID layout; use a stable authored InputActionAsset for cross-session settings profiles. Processor/interactions, runtime control scheme authoring and binding groups are not yet exposed.

`context:assignDevices(ids[,scheme])` replaces a valid InputUser's devices, rejects devices paired to another user, and attempts rollback on failure. The scheme is an existing native PlayerInput control scheme. It checks that all required devices are present and that the actual paired device set matches the requested set. Native PlayerInput auto-switch is disabled during managed assignment and restored when the context closes; the device pairing remains owned by the PlayerInput. Standalone InputUsers release their device pairings on close. Native hotplug behavior and action assets without control schemes still require qualification. There is no shared-device keyboard splitting.

```lua
local player = await(Input.joinLocal({
    definition={controller="player",id="local-two",input="input/horizen-sample",health=true},
    devices={deviceId}
},owner))
local context = Input.forCharacter(player)
Input.setGameplayEnabled(player,true)
```

`Input.joinLocal` constructs an active generated player definition, validates availability before loading, waits for initialization, assigns the specified devices, and only then publishes `character.created`. Failed or cancelled joins destroy the candidate. Native construction may temporarily auto-pair other *unpaired* devices; the explicit assignment is revalidated before publication. This is an explicit join operation, not a global PlayerInputManager auto-join listener. Keep the device selection UI and local player roster in Lua. `context:getControlScheme()` reads the active native scheme. Use Character.destroy or its owner scope to leave.

`Input.forwardControl(context,{move="Gameplay/Move",aim="Gameplay/Aim",use="Gameplay/Fire",slot=0,action=0}[,lookDirection])` samples a Vector2 movement action and optional buttons, forwards only while a network assignment exists and relies on existing server generation, rate and authority checks. Call it from the game update loop; use explicit Network.Control.request for discrete actions. This does not create a second native network avatar or bypass server authorization.

## Advanced physics

```lua
local actor=Entity.create({},owner)
actor:addComponent("rigidbody")
local collider=Physics.addCollider(actor,"capsule",{radius=0.3,height=1.5})
collider:setMaterial({dynamicFriction=0.2,staticFriction=0.3,bounciness=0.1})
local hinge=Physics.createJoint(actor,"hinge",{})
hinge:setMotor({speed=30,force=100})
hinge:setLimits({min=-45,max=45})
```

`Physics.addCollider` supports box, sphere, capsule; accepts size/radius/height/direction/center/trigger, validates primitive dimensions before construction. `Physics2D.addCollider` adds polygon (3–64 points) and edge (2–64 points); duplicate points rejected, polygon topology and native cooking are not independently validated. Existing circle/box/capsule types are preserved. Collider handles accept `setMaterial` and `clearMaterial` with private native materials. `Physics.setColliderMaterial(entity,zeroBasedRootColliderIndex,options)` and its Physics2D counterpart also support existing colliders on owned generic entities. 3D material fields: staticFriction, dynamicFriction, bounciness, frictionCombine, bounceCombine. 2D: friction, bounciness. Prior shared materials are restored when the binding closes if still bound; replacement releases the previous private material. At most 256 live material bindings.

Hinge handles (2D/3D) support `setMotor({enabled=true,speed=...,force=...[,freeSpin=false]})` (freeSpin 3D only) and `setLimits({enabled=true,min=...,max=...})`, with angles and speed in degrees and degrees/second. ConfigurableJoint handles support `setDrive(axis,{spring=...,damping=...,force=...})`, axes x/y/z/angularX/angularYZ/slerp, and `setTarget({position=...,velocity=...,rotation=...,angularVelocity=...})` in Unity joint coordinate conventions. Existing uniform motion settings remain; complete individual angular/linear limit and drive configuration is outstanding. New mutation APIs require owned local non-UCC hierarchies; both joint endpoints require ownership. Existing 2D body setters now enforce invocation ownership too.

```lua
local root=Entity.create({},owner)
root:setActive(false)
local base=Physics.createArticulation(root,{immovable=true,gravity=false})
local arm=Entity.create({},owner)
arm:setParent(root,false)
local joint=Physics.createArticulation(arm,{joint="RevoluteJoint",motion="LimitedMotion",gravity=false})
joint:setDrive({lower=-45,upper=45,stiffness=100,damping=10,force=100,target=20})
root:setActive(true)
```

Articulations require Play Mode, an inactive owned hierarchy, no conflicting rigidbody, and parent-first construction. Root supports immovable; links support FixedJoint, RevoluteJoint, PrismaticJoint, x-axis drive and anchor/anchorRotation. For revolute drives Unity uses degrees; prismatic drives use linear units. `getPosition()` and `getJointPosition()` expose current world position and native reduced-coordinate position (angular reduced coordinates in radians). Destroy the owning hierarchy rather than removing individual articulation bodies. Reparenting active articulation links is not supported. Spherical/multi-axis joints, per-link collision filtering and full articulation drive/solver configuration are outstanding.

Lua script components may now define `onTriggerEnter2D`, `onTriggerStay2D`, `onTriggerExit2D`, `onCollisionEnter2D`, `onCollisionStay2D`, `onCollisionExit2D`. Triggers receive the other entity; collisions receive the existing deferred payload with `other`, `relativeVelocity` and optional first contact `point` (3D-shaped vectors with z=0). Notifications share the existing bounded native queue; no Lua code is run inside native physics callbacks.

## Runtime layered animation state graphs

```lua
local graph=await(Animation.createStateGraph(actor,{
    parameters={moving=false},
    layers={{initial="idle",states={
        {name="idle",clip="animation/horizen-sample-idle"},
        {name="run",clip="animation/horizen-sample-run"}
    },transitions={{from="idle",to="run",parameter="moving",operator="eq",value=true,duration=0.2}}}}
}))
graph:setParameter("moving",true)
graph:evaluate(0.02)
```

Uses native AnimationClipPlayable, AnimationMixerPlayable and AnimationLayerMixerPlayable. Requires an owned generic Animator with no existing controller or other bound Playables. 1–4 layers, 1–16 states and up to 64 transitions per layer; 32 typed Boolean/number parameters. Each layer declares initial, states, optional transitions/weight/additive/mask. The base is full-weight, nonadditive and unmasked; overlays can use an Addressable AvatarMask (`avatarMask` asset type). States specify clip/speed/loop. Transitions have from/to, parameter, eq/ne/gt/ge/lt/le (Boolean only eq/ne), minTime and duration. First matching transition wins; no transition interruption until its blend completes. Manual evaluate accepts 0–0.1 seconds, advances clip sampling and blends two states at a time. Zero-based layer indices for getState/getWeight/setLayerWeight. getState returns destination during blend. `close` releases graph and leases. The implementation samples poses with explicit manual time; root-motion extraction, animation-event fidelity, native AnimatorController graph authoring, arbitrary blend trees and custom animation jobs remain outstanding. Native UCC animators remain excluded.

## Native runtime Timeline authoring

```lua
if Timeline.supportsAuthoring() then
    local sequence=await(Timeline.author(directorEntity,{
        tracks={{name="Movement",type="animation",clips={{
            address="animation/horizen-sample-run",start=0,duration=0.1
        }}}},markers={{name="ready",time=0.05}}
    }))
    sequence:bind(0,actor)
    sequence:play()
    sequence:evaluate(0.08)
end
```

Optional Unity Timeline package adapter uses fixed public TimelineAsset.CreateTrack and AnimationTrack/AudioTrack.CreateClip overloads, with reflected types preserved by linker declarations. No package installation or external files are changed. Supports 1–8 animation/audio tracks, at most 64 nonoverlapping clips total, explicit start/duration/clipIn/speed, one-hour maximum. Source duration is validated. All generated native objects are private and released with the director scope. Output binding uses the existing zero-based output API. `timeline:bindReference(name,entity,type)` and `clearReference(name)` support authored exposed-reference IDs and explicit entity/transform/animator/audioSource types. Changes require a stopped director; dependent scope teardown stops playback. Authored asset code is trusted; it is not sandboxed. Deferred `timeline.marker` events are engine-authored markers, emitted when a forward manual evaluate crosses their timestamp; seek does not fire them. They are not native Timeline SignalAssets or SignalReceivers. Audio, optional Timeline package versions, IL2CPP and real player playback require qualification. Arbitrary track types, native signal authoring, clip extrapolation and overlap blending are outstanding.

## Verification

Run **Horizen > Setup Sample Game**, rebuild Addressables, and run CompletionTwoPrioritySevenTests and CompletionTwoPrioritySevenGameplayTests with the retained test suites. The optional Timeline regression is Explicit. Validate real split-screen rendering, device join/release with multiple physical controllers, native articulation motion, 2D script notifications, layering/masks, and two-peer input forwarding in the target Unity project. Static checks only were performed during packaging; Unity/C# compilation and Unity Test Runner are unavailable. Full UCC camera/view-type construction parity, automatic native multi-possession, full physics material/joint authoring, arbitrary animation-controller/Timeline authoring and native qualification remain outstanding.
