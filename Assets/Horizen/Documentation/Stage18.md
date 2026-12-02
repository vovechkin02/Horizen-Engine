# Stage 18 — UI Toolkit, audio, graphics and platform APIs

## Scope and architecture

Stage 18 extends the Lua-first engine with native, local presentation services. The UI uses Unity UI Toolkit, not a custom renderer or a second UI interpreter. Audio uses AudioSource, AudioClip, AudioMixer and AudioMixerGroup. Graphics uses Unity's existing renderer, materials, particle systems, QualitySettings and RenderSettings. The code uses explicit validated Lua bindings and opaque handles; it does not expose Unity or CLR objects to Lua or edit installed packages. No additional package is required beyond the existing Unity 6 project dependencies, including built-in UIElements, audio and physics modules.

All resource-creating APIs accept an optional Horizen resource scope (default: current scheduler scope). The service owns independent Addressables leases instead of borrowing an asset handle whose caller might release it. Multi-asset operations are transactional; errors and cancellation close the child scope. Native object disposal disables/stops the resource before releasing its leases. Scope closure invalidates associated handles immediately. Unity may defer actual GameObject destruction until end of frame. Presentation resources are local; they do not implicitly synchronize over NGO. A game can drive UI from the existing character snapshots and network variables.

## UI Toolkit

### Documents

| Function | Contract |
| --- | --- |
| `UI.create(options[,scope])` | Await a native on-screen UIDocument. Requires a graphical Play Mode/player. |
| `UI.createTree([scope])` | Synchronous detached native VisualElement tree for construction, schema validation and headless tests. It does not render, process physical input or provide computed layout. |
| `doc:root()` | Root element handle. |
| `doc:find(name)` | First matching named element; nil if absent. |
| `doc:show(visible)` | Show or hide the document without recreating its root. |
| `doc:isAlive()` / `doc:dispose()` | Lifetime query and disposal. |

`UI.create` options: `panel` (required Addressable PanelSettings address), `layout` (optional Addressable VisualTreeAsset/UXML), `styles` (optional dense array of up to eight Addressable StyleSheets/USS), `sortOrder` (-1000 to 1000), `name` (optional). Configure theme, text assets, scale mode and render target through the authored PanelSettings asset. Multiple documents may share a panel. The API does not parse raw UXML strings at runtime. The document GameObject persists across scene changes until its scope closes; use a scene scope for scene-local menus. Configure Unity's runtime input backend or the existing Input System UI input module in the project; the bridge does not modify PlayerSettings or install an EventSystem. UI interaction is client-local; game scripts must validate gameplay requests on the server.

```lua
local scope = Resources.createScope("main-menu")
local menu = await(UI.create({panel="ui/horizen-panel"}, scope))
local root = menu:root()
root:setPicking(false)
local card = root:add("panel", {style={width=320,padding=12,background="#1c2635",radius=8}})
card:add("label", {text="Game Menu",style={fontSize=24,color="#ffffff"}})
local button = card:add("button", {text="Start"})
button:on("click", function()
    Events.emit("menu.start", true)
end, scope)
```

### Controls

`element:add(type[,options])` returns a child. Types: `panel`, `label`, `button`, `textField`, `integerField`, `floatField`, `toggle`, `slider`, `sliderInt`, `progress`, `scroll`, `foldout`, `dropdown`, `list` (virtualized single-selection ListView), `image`. Options: `name`, `text`, `value`, `min`, `max`, `choices`, `style`, `class`, `enabled`, `multiline`, `password`. Set only options applicable to the control. A field's text is its label; its actual input is the value. Text fields are limited to 4096 characters when created by Lua. Dropdown choices are 1–256 unique strings, and `value` is the selected string. Lists use the same string choices and a one-based selected index (0 = no selection). ListView rows are native recycled labels, not persistent Lua element handles. Authored UXML is allowed, but do not mutate internal/recycled implementation elements by querying their internal names.

| Element method | Contract |
| --- | --- |
| `find(name)`, `getName()` | Scoped native name query. |
| `setText(text)`, `getText()` | Label, button text, field label, foldout heading or progress title. |
| `setValue(value[,notify])`, `getValue()` | Typed native values; defaults to no change notification for programmatic writes. |
| `setChoices(strings)` | Replace a dropdown/list's data. |
| `setStyle(table)` | Apply validated inline styles. |
| `addClass(name)`, `removeClass(name)` | Native USS class list. |
| `setEnabled(bool)`, `show(bool)`, `setPicking(bool)` | Native enabled, displayed, pointer-pickable state. |
| `focus()`, `blur()`, `getBounds()` | Native keyboard focus and world bounds (`x,y,width,height`, only meaningful after layout). |
| `on(event,callback[,scope])`, `off(id)` | Scope-owned deferred event subscription. |
| `await(element:loadImage(address[,type]))` | Load `texture` (default) or `sprite` into an Image; independent lease, latest request wins. |
| `isAlive()`, `remove()` | Query lifetime and remove subtree. Root must be disposed via document. |

Events: `click`, `change`, `focus`, `blur`, `pointerDown`, `pointerUp`. Payload `{type,element,value}`; `value` is the native changed scalar/index for change and nil for other events. Button click supports native keyboard activation. No Lua executes synchronously in Unity event callbacks. A subscription queues up to 16 events, processes one yieldable invocation at a time, and isolates script instruction failures. Timeout: 30 scheduler-real-time seconds. Overflow drops newest events. Closing subscription/element/document/caller scope cancels pending callbacks and native registrations. Callback-created resources default to the invocation scope, closed on callback completion; explicitly pass a longer-lived scope to persist resources. The `notify` flag requests a native ChangeEvent; detached controls may not dispatch native events. No raw EventBase object is exposed. Maximum 64 documents, 2048 native elements at construction/add time, 32 subscriptions per wrapped element. Layout-generated native internals can expand later.

Supported styles: width/height/minWidth/minHeight/maxWidth/maxHeight, top/right/bottom/left, margin/padding (all sides or named sides), flexGrow/flexShrink/flexBasis/direction/wrap/alignItems/alignSelf/justify, position/display/overflow, opacity, fontSize, color/background, borderColor/borderWidth/radius, textAlign/whiteSpace. Lengths use pixels, percentages (`"50%"`) or `"auto"` where native style permits it. Enums match Unity names case-insensitively; colors accept HTML strings or `{r,g,b,a?}` with channels 0–1. Full custom styling belongs in USS. This is not the complete UI Toolkit API; arbitrary UXML runtime parsing, all control types, rich list templates, data binding, world-space rendering configuration, IMGUI and uGUI are not supplied.

## Audio

```lua
local audioScope = Resources.createScope("audio")
local music = await(Audio.play("audio/music", {loop=true,volume=0.6}, audioScope))
local sound = await(Audio.play("audio/impact", {spatialBlend=1,follow=enemy}, audioScope))
music:pause()
music:resume()
music:setVolume(0.4)
```

`Audio.play(address[,options[,scope]])` awaits native voice creation. Options: `volume` (0–1), `pitch` (0.01–3), `loop`, `spatialBlend` (0–1), `position` (Vector3) or `follow` (entity handle, mutually exclusive), `minDistance`, `maxDistance`, `mixerGroup` (Addressable AudioMixerGroup address), `priority` (0–256), `startPaused`, `ignoreListenerPause`. 128 live voices; a non-looping voice is released after playback ends. Voice hosts are independent local GameObjects and follow entity position without modifying the entity. Despawning/destroying the followed entity closes its voice scope. A valid active AudioListener (typically a Camera with `audioListener=true`) is required for audible output. Audio is not automatically sent over the network.

Voice methods: `isAlive`, `stop`, `pause`, `resume`, `getState`, `getDuration`, `getTime`, `seek(seconds)`, `getVolume`, `setVolume`, `setPitch`, `setLoop`, `setSpatialBlend`, `setPosition`. Stop releases the voice. Paused voices retain the clip and mixer group. Seeking uses Unity's clip playback semantics (compressed/streaming clips can be less precise). `Audio.getVoices()` lists live voices; `Audio.stopAll()` stops Horizen-managed voices only. `Audio.getMasterVolume` / `setMasterVolume`, `Audio.isPaused` / `setPaused` control the local AudioListener state, restored on VM shutdown.

`await(Audio.openMixer(address[,scope]))` loads a mixer asset (one handle per native mixer per VM, max 16); `mixer:get(parameter)` returns an exposed float or nil; `mixer:set(parameter,value)` changes an exposed parameter; `mixer:transition(snapshotName,seconds)` requests a native snapshot transition; `mixer:dispose()` releases the lease. Up to 128 modified parameters per mixer. Disposal restores the numeric values observed before first modification, not the previous override-vs-snapshot state or previous active snapshot. Author buses, routing, effects, exposed parameters and snapshots in Unity. Dynamic mixer construction, DSP processing, voice chat, scheduled sample-accurate playback and automatic multiplayer audio replication are not implemented.

## Graphics

`Graphics.getDevice()` returns `name`, `api`, `memoryMB`, `maxTextureSize`, `supportsCompute`, `headless`, `pipeline`. `getQualityLevels()` returns ordered project quality names; `getQuality()` returns `level` (one-based), `vSync`, `antiAliasing`, `lodBias`, `shadowDistance`, `textureMipmapLimit`, `anisotropicFiltering`, `shadows`. `setQuality(options)` changes supplied fields (AA 0/2/4/8, valid level and native enums); the service restores the touched quality profiles at VM shutdown. Settings are local and some may be ignored by the active render pipeline.

`Graphics.getEnvironment()` / `setEnvironment(options)` exposes `fog`, `fogColor`, `fogMode`, `fogDensity`, `fogStart`, `fogEnd`, `ambientColor`, `ambientIntensity`, `reflectionIntensity`. RenderSettings affect the active scene; the baseline of the most recently edited active scene is restored at shutdown only if it is still active. Use scene-authored render settings for persistent scene configuration; the API does not switch scenes to restore inactive environment settings.

`Graphics.getRendererCount(entity)` returns the number of child/root renderers; `Graphics.getRenderer(entity[,index])` returns a handle or nil (one-based native enumeration index). Methods: `isVisible`, `isEnabled`, `setEnabled`, `getMaterialCount`, `setShadows(mode,receive)`, `getBounds` (`center,size`). Mutating renderer state is a direct local change until the game changes it again or destroys the entity. `Graphics.particles(entity[,index])` selects a native ParticleSystem; methods `play`, `pause`, `stop([clear])`, `emit(count)`, `getCount`, `isPlaying`, `setSpeed`, `setStartColor`. Generic renderer/particle mutations require a local, non-network hierarchy; network characters use their native replication pathways or game-defined client visual effects. This avoids modifying network prefab layouts and authoritative state.

```lua
local material = await(Graphics.bindMaterial(entity,"materials/horizen-sample",0,scope))
if material:hasProperty("_BaseColor") then
    material:setColor("_BaseColor", "#6395ff")
end
```

`Graphics.bindMaterial(entity,address[,slot[,scope]])` requires a root Renderer with an existing slot (zero-based). It independently loads the asset, creates a private material instance and remembers the original slot. Only one binding per slot. Methods: `isAlive`, `hasProperty`, `getFloat`, `setFloat`, `getColor`, `setColor`, `setVector` (`x,y,z,w`), `await(setTexture(property,address))`, `setKeyword`, `setRenderQueue`, `dispose`. Typed property operations reject mismatches. Texture loads are lease-owned and superseded per property; 32 texture properties per binding. Restore the original material only if the renderer still contains the owned clone; external replacement invalidates the binding. Shader-specific property names and keywords must be authored by the game; no shader compilation or arbitrary render pipeline construction is performed. Cap 128 bindings. Post-processing volume profiles, HDR settings, compute dispatch, custom render passes and procedural mesh generation remain outstanding.

## Platform and frame pacing

`Screen.getSize`, `getResolutions`, `getSafeArea`, `getDpi`, `getMode`, `setResolution(width,height[,mode])`; requested display settings apply asynchronously at native frame boundaries and may be platform-dependent. `Cursor.getVisible`, `getLockMode`, `set(visible,mode)`; mode is a native CursorLockMode name. `Application.getInfo()` returns local platform/version/language/editor/batch/focus/headless/system capability fields; `Application.getTargetFrameRate` / `setTargetFrameRate` (positive or -1). `Time.getScale` / `setScale(0–4)`, `getDeltaTime`, `getUnscaledDeltaTime`, `getFrameCount`. Existing `Application.quit` and scheduler Time APIs are unchanged. Time-scale changes are forbidden while NGO/cloud networking is active, and the bridge restores a Stage 18 override when a session becomes active. Global cursor, resolution, target frame rate and time-scale overrides are restored on VM shutdown where supported. Screen/cursor writes require a graphical Play Mode/player. File persistence, localization and settings storage are Stage 19.

## Asset types and qualification

New typed Addressables loads: `panelSettings`, `visualTree`, `styleSheet`, `audioMixer`, `audioMixerGroup`. Existing `audio`, `texture`, `sprite`, `material` types remain available. Re-run **Horizen > Setup Sample Game**: the editor creates a PanelSettings asset, material and renderer prefab, and registers them plus the authored UXML/USS/theme and original generated WAV sample. No assets outside Assets/Horizen are overwritten except the explicit existing sample setup's normal Addressables/build settings changes. The HUD appears in graphical runs and includes an optional sound-preview button. It creates no cloud resources. Run all existing suites, `StageEighteenRuntimeTests`, and `StageEighteenPresentationTests`. The graphical PlayMode tests are skipped on a null graphics device. Confirm actual UI input with the project's selected input backend, mixer routing with an authored mixer, spatial playback, dynamic resolution, scene transitions, private material behavior and standalone IL2CPP. No Unity execution, package import or native compilation has been performed in the delivery environment.

API references consulted: Unity 6 [PanelSettings](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/UIElements.PanelSettings.html), [VisualTreeAsset](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/UIElements.VisualTreeAsset.html), [Material](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Material.html), [QualitySettings](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/QualitySettings.html), [AudioMixer](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Audio.AudioMixer.html). The existing baseline is Unity 6000.6.11f1; native API/runtime compatibility still needs qualification on that exact editor.
