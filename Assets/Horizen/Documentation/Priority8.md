# Priority 8 — Presentation completion pass (0.19.8)

This pass extends Stage 18 with native UI controls and authored template composition, audio DSP scheduling and filters, private procedural geometry, camera render textures, bounded compute dispatch, optional render-pipeline volumes and HDR output requests. All changes are under Assets/Horizen. No project settings, packages or vendor files are changed by this archive. Existing APIs remain available.

## UI Toolkit

New controls: `radio`, `radioGroup` (zero-based choice index), `doubleField`, `vector2Field`, `vector3Field`, `minMaxSlider` (value `{x=lower,y=upper}`). They use native fields, typed `getValue`, `setValue(value[,notify])` and deferred change subscriptions. Radio group choices are dense unique strings; list selection remains one-based with 0 for no selection. New options: `tooltip` and `readOnly` (textField only). Additional styles: alignContent, fontStyle, visibility, textOverflow, letterSpacing, wordSpacing and individual corner radii. New events pointerEnter, pointerLeave, keyDown, keyUp carry the existing event envelope (no raw key payload). Native element handles support `getChildren`, `setTooltip`, `setFocusable`.

```lua
local doc = UI.createTree(owner)
local root = doc:root()
local range = root:add('minMaxSlider',{min=0,max=100,value={x=10,y=90}})
local radio = root:add('radioGroup',{choices={'Low','High'},value=0})
local template = await(root:cloneTemplate('ui/horizen-row'))
template:find('row-text'):setText('Example')
local list = root:add('list',{choices={'Alpha','Beta'}})
await(list:setListTemplate('ui/horizen-row','row-text'))
```

Templates use imported Addressable VisualTreeAssets, not runtime parsing of arbitrary UXML text. Clones own a lease until removed or their containing scope closes. Custom list templates must contain the specified Label and at most 16 elements; rows remain virtualized, with no stable row handles or arbitrary Lua row callbacks. `setChoices` resets the row template. Editor-only fields and the entire UI Toolkit styling/control catalog are not exposed. UXML/USS from trusted game content only.

## Audio

`Audio.getDspTime()` and `Audio.getOutputSampleRate()` expose native audio clock information. `Audio.play(address,{delay=seconds,pan=...,doppler=...,spread=...},scope)` schedules playback with `AudioSource.PlayScheduled` relative to the DSP clock **after** clip loading. Delay 0–300 seconds; positive delay cannot combine with `startPaused`. Pending voices report `scheduled`; stop cancels them; pausing before the scheduled start is rejected. Existing lease and voice capacity rules apply.

```lua
local voice = await(Audio.play('audio/horizen-tone',{delay=0.5,volume=0.6},owner))
voice:configureFilters({lowPass=4000,highPass=100,echo={delay=180,decay=0.4,wet=0.25,dry=1}})
voice:setPan(0.1)
voice:fade(0,2,true)
```

`configureFilters` accepts lowPass/highPass cutoff Hz, distortion level 0–1 and echo options (delay milliseconds, decay, wet, dry). Omitted filters are disabled. Config validates before changing filters. `fade(volume,seconds[,stopAfter])` uses scheduler real time, independent of game time; `setVolume` cancels fades. `getSpectrum([count])` returns 64–2048 power-of-two FFT bins (channel 0). Sample-accurate scheduled onset depends on the native audio backend, asset readiness and platform; fades are main-thread interpolated, not sample-accurate. No custom audio-thread Lua callbacks, arbitrary DSP graph authoring, dynamic AudioMixer construction, or voice chat.

## Procedural graphics

```lua
local actor=Entity.create({},owner)
actor:addComponent('meshFilter')
actor:addComponent('meshRenderer')
local mesh=Graphics.bindMesh(actor,{
    vertices={Vector3.new(0,0,0),Vector3.new(1,0,0),Vector3.new(0,1,0)},
    triangles={1,2,3}
},owner)
assert(mesh:getTriangleCount()==1)
mesh:close()
```

Native mesh generation validates 3–8192 vertices, triangle index array up to 49152 entries, optional UV and normal arrays; indices are one-based. Recalculates normals (unless supplied) and bounds. Requires an owned generic entity with root MeshFilter; no automatic material or collision geometry. `getVertexCount`, `getTriangleCount`, `getBounds` (local bounds size), `isAlive`, `close`. Restores original sharedMesh on cleanup if still bound. External replacement or entity death expires the handle. `renderer:setSorting(layerName,order)` and `material:setTextureTransform(property,{x,y},{x,y})` extend existing native bindings.

`Graphics.bindRenderTarget(cameraEntity,{width=512,height=512,hdr=true,depth=24,samples=1},owner)` creates a private RenderTexture and assigns an owned local camera; requires a graphics device. Width and height 1–2048, samples 1/2/4, depth 0/16/24; HDR uses ARGBHalf if supported. Eight render targets and 16,777,216 sample-pixels total, 64 combined geometry/compute resources. `getWidth`, `getHeight`, `isHdr`, `isAlive`, `close`; restores the previous camera target. No raw render texture userdata or arbitrary render-pass scripting.

## Compute

```lua
local kernel=await(Graphics.openCompute('compute/horizen-double',{
    kernel='DoubleValues',buffer='Values',count=8
},owner))
kernel:write({1,2,3,4,5,6,7,8})
kernel:dispatch()
local values=kernel:read()
kernel:close()
```

Trusted authored Addressable ComputeShader only; per-handle shader instance and one structured float buffer (1–65536 values). One-dimensional kernel thread group, exact multiple of group size, one dispatch per frame per handle; synchronous `read` can stall the GPU and rejects nonfinite data. Kernels must respect buffer bounds, and must be trusted: arbitrary shaders are not sandboxed. No shader source compilation, generic GPU buffer layouts, asynchronous readback or custom render pipeline passes.

## Post-processing and HDR

`Graphics.supportsVolumes()` checks for the active SRP and optional native Core RP types. `Graphics.openVolume(address,{layer=0,priority=0,weight=1},owner)` creates a private global Volume with a cloned authored VolumeProfile and cloned components. `setWeight`, `set(parameter,value)`, `isAlive`, `close`. Supported URP parameters: bloomIntensity, bloomThreshold, exposure, contrast, saturation, vignetteIntensity, chromaticAberration, filmGrain. The matching native component must already exist in the profile; the camera must have post-processing enabled and include the volume layer. No URP package installation or arbitrary reflection API. HDRP profile weights can be used if the Core RP adapter is compatible, but named parameter editing is URP-only. Linker declarations preserve reflected types where installed.

`Screen.getHdr()` returns available/active/pending. `Screen.requestHdr(bool)` requests main-display mode changes; poll until completed. `Screen.setHdrTonemapping(bool)` requires active HDR output. HDR requires project configuration, graphics API and display support. Shutdown attempts to restore the prior mode and tonemapping, but a pending asynchronous mode change may prevent restoration. HDR render textures are separate from monitor HDR output. Multiple displays, HDR calibration, advanced pipeline-specific rendering and full environment restoration across scenes remain outstanding.

## Particle configuration

```lua
local actor=Entity.create({},owner)
actor:addComponent('particleSystem')
local particles=Graphics.particles(actor)
particles:stop(true)
particles:configure({duration=3,loop=true,lifetime=1,speed=2,size=0.25,
    rate=40,shape='Cone',radius=0.3,angle=20,noise=true,noiseStrength=0.2,
    velocity={x=0,y=1,z=0},color='#FFAA00'})
particles:play()
```

Supported main fields: duration, loop, lifetime, speed, size, maxParticles, gravity, simulationSpace (Local/World). Emission rate; Sphere/Cone/Box/Hemisphere shape, radius, angle; noise enable/strength; constant velocity; constant start color. Requires stopped particle system. Unspecified native curves and gradients are left intact. Existing particle operations and local-network authority guards remain. Complex curves, bursts, collision, trails, sub-emitters, texture animation, force fields and custom particle jobs remain outstanding.

## Qualification

Run Horizen > Setup Sample Game again to register `ui/horizen-row` and `compute/horizen-double`, rebuild Addressables, and run `PriorityEightRuntimeTests` and `PriorityEightPresentationTests` along with earlier tests. Qualify the optional SRP adapter on the installed URP, actual HDR display and player settings, DSP scheduling with loaded streaming clips, GPU workloads and IL2CPP. No Unity Editor, native compilation or test runner was available during packaging. The supplied code is statically validated only; no claims of complete Stage 18 parity or runtime qualification are made.
