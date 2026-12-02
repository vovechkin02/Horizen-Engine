# Third completion pass — Priority 7: Camera, input, physics and animation

Version 0.19.27 extends the supplied 0.19.26 archive. All source changes are inside `Assets/Horizen`; no external package or project settings are changed. NGO remains protocol 25. This implementation is bounded and must be compiled and tested with the actual Unity/UCC package versions.

## Independent native local cameras

Create active offline player characters with distinct paired native PlayerInput devices, then create two or more owned UCC cameras with `ucc=true, playerInput=true, active=false`. Configure a layout first, and attach each camera using the new explicit API. Device assignment disables native automatic control-scheme switching for managed players. Native CameraController/CameraControllerHandler attachment is used, not a parallel look source.

```lua
local left=Camera.create({ucc=true,playerInput=true,active=false})
local right=Camera.create({ucc=true,playerInput=true,active=false})
Camera.setLayout({left,right},'horizontal',1)
Camera.possessLocal(left,firstPlayer)
Camera.possessLocal(right,secondPlayer)
local assignments=Camera.getPossessions()
Camera.releaseLocal(right)
```

`Camera.possessLocal(camera,character)` requires an existing layout, an owned active initialized player, at least one assigned device, no missing required devices, disabled automatic scheme switching, and unique player/device membership. Native UCC still enforces perspective compatibility. This preserves per-character native input and look sources; global vendor UI, audio, first-person visibility layers and camera-specific render pipeline behavior require qualification. `Camera.releaseLocal(camera)` detaches that player. `Camera.getPossessions()` returns camera/character pairs. `Camera.getPossessed()` remains a legacy primary/single possession query. `Camera.release()` releases all managed player possessions. Clearing or replacing the layout detaches secondary possessions and returns to primary-camera rendering. Local assignments are checked in the camera poll for required-device loss, duplicate devices or a network session starting. Reattach explicitly after a device returns. The previous single-camera possess API remains exclusive.

`Input.joinLocal` and `Input.forCharacter(...):assignDevices(...)` can be used to configure the players. `Horizen > Setup Sample Game` now generates a separate `input/horizen-local-gamepad` asset with a Gamepad scheme and native UCC action names; it does not replace existing Stage 9 sample controls. A native two-player fixture uses two virtual gamepads. Multiple simultaneous native cameras are opt-in, offline only, and not yet qualified on the target project. Automatic joining on button press, shared keyboard splitting, comprehensive native view-type parameter authoring and split-screen pointer routing remain outstanding.

## Runtime control schemes and device changes

```lua
local context=Input.create({maps={{name='Gameplay',actions={{name='Jump',type='Button',bindings={
    {path='<Gamepad>/buttonSouth',groups='Pad',interactions='press'},
    {path='<Keyboard>/space',groups='Keyboard'}
}}}}},schemes={{name='Pad',devices={{path='<Gamepad>'}}},{name='Keyboard',devices={{path='<Keyboard>'}}}}})
context:createUser()
context:assignDevices({deviceId},'Pad')
context:enableMap('Gameplay')
```

Runtime input asset construction supports up to 16 native schemes, each with a unique name/binding group and 1–8 required or optional distinct device layout paths. At least one requirement must be mandatory. Existing string bindings remain supported. Binding tables accept path, groups, processors and interactions (native registered names/parameter strings, up to 256 characters each). Native Input System resolves these strings; unsupported custom processors/interactions are not dynamically implemented by Lua. Device schemes are validated with the native matching API before changing assignments, and previous assignment/scheme is restored on errors where possible. Native standalone users may activate the specified scheme; existing PlayerInput users use their native switch method. An assignment cannot steal another user's paired or lost device. `getControlSchemes()` lists name/group; `getControlScheme()` returns the active scheme; `getDeviceStatus()` returns paired/lost counts and missingRequired. `context:onDeviceChange(callback[,scope])` subscribes to deferred native user change notifications (change name, optional device ID and layout); use existing `off` to unsubscribe. Native subscriptions are removed with the context lifetime. No automatic takeover of another user's device or native PlayerInputManager auto-join is introduced. Runtime input assets still have generated GUIDs, not cross-session stable binding profile identities.

## Physics joints and mesh colliders

```lua
local joint=Physics.createJoint(body,'configurable',{})
joint:configureAxes({x='Limited',angularX='Limited',angularY='Locked'})
joint:configureLimits({linear={limit=2},lowX={limit=-30},highX={limit=45},linearSpring={spring=30,damping=5}})
local configuration=joint:getConfiguration()
```

Individual x/y/z and angularX/Y/Z modes accept native `Locked`, `Limited` or `Free`. Native limit configuration supports linear, lowX, highX, angularY, angularZ, with optional bounce/contactDistance; linearSpring, angularXSpring and angularYZSpring specify spring/damping. Full provided values and inverted limits are checked before applying. The linear limit and angular Y/Z spring remain shared by Unity's native joint representation. Existing drive and target APIs remain available. Read-only configuration exposes motion modes and basic linear/angular X limits.

`Physics.createArticulation` now accepts `SphericalJoint` with twist/swingY/swingZ lock modes, and a `linearAxis` x/y/z for prismatic joints. Existing one-argument setDrive remains compatible; the new `joint:setDrive('y',options)` selects a native x/y/z drive. `getJointPositions()` returns the reduced-coordinate array. Angular drive targets use degrees, reduced-coordinate angular positions use radians. The hierarchy must be owned, inactive and parent-first at construction. Writes require live authority over both the link and immediate parent. Native articulation solver behavior is unverified.

`Physics.addMeshCollider(entity,{vertices=...,triangles=...,convex=true,trigger=false})` creates an independently owned Mesh and MeshCollider. Triangle indices are one-based; bounds, index validity, nondegenerate triangles, and noncoplanarity for convex meshes are validated. Convex geometry is capped at 255 vertices/triangles, nonconvex at 4096 vertices/triangles. Nonconvex meshes require static/kinematic ordinary bodies, cannot be triggers or attached to articulations. Native cooking and arbitrary invalid/self-intersecting topology are not guaranteed; Unity/PhysX still decides whether the mesh cooks. Scope disposal and collider removal detach and destroy the private mesh. Archive serialization of these new meshes/joints remains future work.

## Native 1D blend states

```lua
local graph=await(Animation.createStateGraph(actor,{parameters={speed=0},layers={{initial='move',states={{name='move',blend={parameter='speed',children={{clip='animation/horizen-sample-idle',threshold=0},{clip='animation/horizen-sample-run',threshold=1}}}}}}}}))
graph:setParameter('speed',0.25)
graph:evaluate(0.02)
local weights=graph:getBlendWeights(0)
```

A state can specify either one clip or one 1D blend descriptor with a numeric parameter and 2–8 strictly increasing threshold/Addressable clip pairs. Uses nested native AnimationMixerPlayable nodes; values clamp to endpoint clips and linearly interpolate neighbouring weights. State speed and loop apply to each clip's own manual time; cross-state transitions, masks and layers retain their existing rules. `getBlendWeights(layerIndex)` returns the current state's last evaluated child weights. A total 96-asset request cap applies. This is a runtime Playables graph, not a generated Unity AnimatorController asset. Phase-synchronized locomotion blending, 2D trees, native root motion, arbitrary runtime rig jobs and controller authoring remain outstanding.

## Timeline overlapping clips

```lua
local sequence=await(Timeline.author(director,{tracks={{name='Movement',type='animation',clips={
    {address='animation/horizen-sample-idle',start=0,duration=0.6,easeIn=0.1},
    {address='animation/horizen-sample-run',start=0.4,duration=0.6,easeOut=0.1}
}}}}))
sequence:bind(0,actor)
sequence:play()
```

Adjacent noncontained two-clip overlaps are supported through the optional Timeline package's public blend duration properties. Triple overlaps, fully contained clips, identical start times, overlapping ease/blend on the same edge and combined durations beyond the clip length are rejected before resource loading. Nonoverlapping edges may have explicit easeIn/easeOut. Public setters are checked at runtime; unsupported package versions fail rather than silently dropping the blend. Existing source length, track, binding and resource lifetime restrictions remain. Existing deferred Lua timeline markers are unchanged; native SignalAsset/SignalReceiver authoring, arbitrary track types and extrapolation remain outstanding.

## Qualification

Two new EditMode tests exercise control-scheme validation and physics geometry/limit mutation. Three explicit PlayMode tests extend the prior native gameplay fixture for split-screen possession, blend states/spherical drives and Timeline overlaps. Run Setup Sample Game and rebuild Addressables before native fixtures. Run full retained Unity test suites. Physical-device hotplug, native camera visibility/audio, animation sampling and native cooking/Timeline behavior require actual project qualification. No Unity editor or C# compiler is available in the packaging environment; static validation and Python tests are not substitutes for native compilation.
