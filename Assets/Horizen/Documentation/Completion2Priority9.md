# Completion pass 2 — Priority 9: Presentation and developer tools

Version 0.19.19, based on 0.19.18. Changes are confined to Assets/Horizen; all previous asset GUIDs and prior supported manifests are preserved. This is an implementation pass, not complete native Unity feature parity or a compiled player qualification.

## Native UI Toolkit collections and data refresh

`tree` is a virtualized native TreeView. Provide a dense `items` array when adding the control, or replace it with `element:setTreeItems(items)`. Rows have positive unique integer IDs, text and optional children. There are at most 512 rows total, with at most 12 nested levels. IDs rather than visible row indexes are used by `getValue`, `setValue`, and `change`; zero clears selection. `expandTreeItem(id, expanded)` expands or collapses an identified node. Existing list, dropdown and radio selection conventions remain unchanged. Collection internals cannot be traversed as normal game-authored children.

```lua
local document = UI.createTree()
local tree = document:root():add("tree", {
    items = {
        {id = 1, text = "Inventory", children = {
            {id = 2, text = "Equipment"},
            {id = 3, text = "Resources"}
        }}
    }
})
tree:expandTreeItem(1, true)
tree:setValue(2)
assert(tree:getValue() == 2)
```

`element:applyData(data, path, property)` explicitly refreshes `text` or `value` from a plain Lua table. Paths contain up to eight dotted string keys. Value refresh does not raise change notifications. This is one-way snapshot binding; no arbitrary expressions, metatable evaluation, native CLR data sources or implicit continuous observation. Existing UXML and list template APIs remain available.

Detailed input event names are opt-in: `pointerDownDetail`, `pointerUpDetail`, `pointerMoveDetail`, `keyDownDetail`, `keyUpDetail`. Pointer payload fields are `x`, `y` (current target local coordinates), `pointerId`, `button`, `pressedButtons`, `clickCount` and `modifiers`. Keyboard payload fields are `key` and `modifiers`. The existing callback envelope and bounded deferred scheduling are unchanged; raw event objects and typed password characters are not exposed. Existing event names retain previous payloads.

## Logical audio buses

`Audio.createBus(name[, options[, scope]])` creates a scope-owned logical gain group, with `volume` in [0,1] and `muted`. Up to 32 unique bus names are allowed. `Audio.getBus(name)` returns the live handle or nil. Use `bus` in `Audio.play` options. Voice volume is independent of bus volume and fades; the effective source gain is the product, or zero when muted. `voice:getEffectiveVolume()` excludes the separate listener and authored mixer gains. Closing a bus stops its dependent voices. Pending loads fail if their bus is no longer live. Existing AudioMixerGroup routing still works independently of the logical bus.

```lua
local owner = Resources.createScope("sound")
local music = Audio.createBus("music", {volume = 0.5}, owner)
local voice = await(Audio.play("audio/horizen-tone", {
    bus = "music", volume = 0.8, loop = true
}, owner))
assert(math.abs(voice:getEffectiveVolume() - 0.4) < 0.001)
music:fade(0, 2)
```

Bus methods: `getName`, `getVolume`, `getMuted`, `setVolume`, `setMuted`, `fade(volume, seconds)`, `isAlive`, `close`. Buses are logical gain groups, not dynamically generated native AudioMixer routing graphs. Voice chat, native microphone transport, custom DSP and runtime mixer effect topology are not implemented.

## Runtime texture resources

`Graphics.createTexture(options[, scope])` constructs a writable RGBA32 Texture2D with no mipmaps; dimensions 1–1024 subject to hardware limits. The shared runtime texture registry accepts up to 64 live handles, including camera targets. Writable textures have a total 4,194,304-pixel budget. Options: width, height, color, linear, filter (Point/Bilinear), wrap (Clamp/Repeat). Color is a HTML color string or normalized RGBA table. Coordinates are zero-based native texture coordinates from bottom left. `setPixels(x,y,width,height,colors)` validates the whole dense patch, at most 16,384 pixels, then uploads it. `fill(color)` changes the full image. `getPixel`, `getWidth`, `getHeight`, `isAlive`, `close` expose bounded native operations.

```lua
local owner = Resources.createScope("preview")
local document = UI.createTree(owner)
local image = document:root():add("image")
local texture = Graphics.createTexture({width=4,height=4,color="#202020"}, owner)
texture:setPixels(0,0,2,1,{"#ff0000","#00ff00"})
image:setRuntimeImage(texture)
texture:close()
```

`image:setRuntimeImage(textureOrTarget)` and `material:setRuntimeTexture(property, textureOrTarget)` accept registered handle identities, including the result of `Graphics.bindRenderTarget`. The source owns its native texture; the consumer owns a secondary cancellation link. On source disposal the current dependent reference is cleared before native release. A newer binding supersedes old bindings. A pending Addressable image/material load cannot overwrite a newer runtime binding. No arbitrary external Unity object or shader invocation is exposed.

`mesh:updateVertices(vertices)` updates the existing topology with the exact same number of vertices, validates all positions and recalculates normals and bounds. Triangle indexes, UVs and topology remain as originally bound. Arbitrary mesh topology editing and mesh-collider recooking are not supplied.

`kernel:readAsync()` returns an engine operation for native AsyncGPUReadback. The result is copied into a bounded managed float array in the completion callback and converted to a Lua array by the scheduler. Read/write/dispatch are blocked during readback; cancellation suppresses result delivery. Buffer disposal waits for a pending request before releasing the native buffer. This can incur a native blocking wait at shutdown. Hardware support is required. Trusted authored compute shaders and original dispatch limits remain mandatory.

## Lighting and particles

`Graphics.getLight(entity[, index])` returns a handle for an existing native Light (one-based hierarchy index) or nil. `light:get()` returns type, enabled, color, intensity, range, spotAngle and shadows. `light:configure(options)` supports those properties except type. Spot angle can only be supplied for spot lights. Ownership and local hierarchy checks apply to mutations. Native light units and rendering depend on the render pipeline; this is not a general HDRP/URP custom lighting pass API.

`particles:configureAdvanced(options)` is separate from the original `configure`. Stop the system before applying. Supported options:

- `bursts`: 0–32 sorted entries `{time,count,cycles?,interval?,probability?}`, constrained to the current native duration.
- `sizeCurve`: 2–16 strictly increasing normalized time/value keys.
- `colorGradient`: 2–8 strictly increasing normalized time/color keys, including alpha.
- `trails`: `{enabled?,ratio?,lifetime?}`.
- `collision`: `{enabled?,mask?,bounce?,dampen?}` using native 3D world collision.

```lua
local particles = Graphics.particles(effect)
particles:stop(true)
particles:configure({duration=2,loop=false})
particles:configureAdvanced({
    bursts={{time=0,count=12}},
    sizeCurve={{time=0,value=1},{time=1,value=0}},
    colorGradient={{time=0,color="#ffffff"},{time=1,color="#ffffff00"}},
    trails={enabled=true,ratio=0.5,lifetime=0.2},
    collision={enabled=false}
})
```

The extension validates supplied options before mutation; omitted modules remain unchanged. It does not author arbitrary particle curves, GPU VFX Graphs, sub-emitter graphs, custom render passes or render-pipeline-specific shaders.

## Editor development controls

Open **Horizen > Development > Runtime Controls** with exactly one active offline Editor VM. Select a previously loaded module and a project TextAsset; **Watch imported source for changes** validates and reloads the current source, then watches its imported asset dependency hash while the window is open. Changes reload the source revision after successful compilation. Failed compilation preserves the previous accepted revision and reports the error. Unwatch removes the registration. Watches are not a standalone filesystem monitor; they stop when the window closes or the available session disappears. Module initializer side effects are not transactional. Existing running coroutines are not replaced.

`Modules.follow(module, member)` creates a stable Lua forwarding function that calls the current required module member on every subsequent invocation. Register that function as an existing callback when opt-in live replacement is desired. Modules must return a plain table with a named function. A missing or invalid member raises an error; a failed new initializer is not silently replaced by old code. The forwarding function does not transfer existing module state.

```lua
local onUpdate = Modules.follow("game.player", "update")
return {
    update = function(deltaTime)
        onUpdate(deltaTime)
    end
}
```

Named checkpoints now record actual MoonSharp source name and line, up to 32 stack frames and optional simple named-symbol previews configured in the Editor (up to 24 names). The inspected symbol may be a local, upvalue or global, as resolved by MoonSharp; scalar previews are bounded, non-scalars show only type. Inspection is read-only and taken while the checkpoint call is executing, not an arbitrary paused-frame evaluator. Source checkpoints match source name and call line at an explicitly authored checkpoint. A named checkpoint still accepts portable state. Continue and Next checkpoint retain the existing cooperative behavior. No arbitrary source-line suspension, arbitrary evaluation or full source-level step-in/step-out is claimed. These controls are Editor/offline only.

The same window exports a Lua language-server library (LuaLS) from the registered startup API contracts. Output includes actual module paths and known required/optional argument counts, reviewed parameter names/types and option schemas for selected core and new presentation APIs, and new handle class definitions. Unreviewed parameters and results are `any`, not guessed signatures. Unknown arity uses `...`. Place the exported `.lua` in a LuaLS workspace library, not the game script Addressables. The generator is run in Unity; no live VM export was produced in this environment. The source binding index remains reproducible with `python Assets/Horizen/Tools/generate_api_index.py --check`.

## Qualification

The added EditMode fixtures exercise trees, data refresh, bus and mesh scope cleanup, API contracts, forwarding and checkpoint inspection. PlayMode fixtures exercise texture and camera-target consumers, native audio buses, particle modules, and asynchronous compute readback using existing registered sample assets. Run **Horizen > Setup Sample Game** and rebuild Addressables for the earlier fixture assets. Unity compilation, Test Runner, GPU backend, Editor watch and LuaLS diagnostics have not been executed in the packaging environment. Prior stage and completion-pass tests remain in the archive.

Outstanding: broader UI Toolkit collections and bidirectional text shaping, automatic two-way data binding, runtime audio mixer topology/voice chat, arbitrary mesh topology and render passes, full particle/sub-emitter graphs, general source-level Lua debugger, full typed signatures for every module and dynamic handle, complete character and item recipe editors, and native runtime qualification. Priority 10 remains the project-wide vendor migration and deployment pass. Stage 20 has not commenced.
