# Completion pass 3 — Priority 9: Presentation and development tooling

Engine 0.19.29, based on the supplied 0.19.28 Priority 8 archive. Changes remain in Assets/Horizen; NGO protocol 25 and previous manifest versions are retained. The additions extend existing native presentation APIs rather than introducing a separate UI, audio, or graphics engine.

## Scoped automatic UI data binding

```lua
local owner = Resources.createScope('settings')
local document = UI.createTree(owner)
local model = {settings={volume=0.5,title='Audio'}}
local label = document:root():add('label')
local slider = document:root():add('slider',{min=0,max=1})
label:bindData(model,'settings.title','text','oneWay',owner)
slider:bindData(model,'settings.volume','value','twoWay',owner)
model.settings.title = 'Sound'
```

`element:bindData(data,path,property[,mode[,scope]])` binds one scalar path per element, with at most 128 active bindings in a document. The path is a dotted sequence of at most eight plain string keys, each at most 64 characters. Every intermediate value must remain a plain table without a metatable; the leaf must remain a string (up to 4096 characters), Boolean or finite number of the original type. `text` requires a string; `value` requires the matching supported native control type. Vector, password and collection-index value bindings are deliberately excluded. `oneWay` (default) refreshes the native control without a change event. `twoWay` requires a supported native value change event and writes a queued scalar edit back during the next presentation poll, never from inside the native UI event callback. The most recent pending edit is coalesced; a source value change or replacement of the leaf table wins if both sides change before a poll. Non-notifying control writes are not propagated and will be restored from the source on poll. A normal native conversion (for example float precision) can differ from the source number; native readback is tracked separately to avoid repeatedly writing the same value.

`element:unbindData()` releases the binding. Closing the caller scope, removing the element, closing its document or losing execution authority releases the registration and stops future writes. Invalid paths or native value conversions stop the binding and log a diagnostic rather than failing the whole game. The data table remains owned by the game; this is not a reactive expression engine, arbitrary CLR binding, or security sandbox for intentionally aliased Lua tables. Use one writer per model path. The existing explicit `applyData` remains available.

## Stable-key virtualized list rows

```lua
local list=document:root():add('list')
list:setRows({{key='iron',text='Iron'},{key='wood',text='Wood'}})
list:selectKey('wood')
list:setRows({{key='wood',text='Wood (4)'},{key='iron',text='Iron (2)'}})
assert(list:getSelectedKey()=='wood' and list:getValue()==1)
```

`setRows` accepts a dense array of up to 512 `{key,text}` rows, including an empty list. Keys must be unique nonblank strings of up to 128 characters; text may repeat and is limited to 512 characters. The full roster is checked before replacing native data. Selection follows a stable key when reordering or updating labels, and clears when the key disappears. `selectKey(key[,notify])` selects a key, or nil to clear; `getSelectedKey` returns the key or nil. Existing one-based index values and change payloads remain compatible. Refresh resets an authored row template; reapply `setListTemplate` if required. `setChoices` returns to the legacy non-keyed list. This is not a generalized multi-column collection or arbitrary recycled-row Lua renderer.

## Hierarchical logical audio buses

```lua
local master=Audio.createBus('game',{volume=0.5},owner)
local effects=Audio.createBus('effects',{parent='game',volume=0.4},owner)
assert(math.abs(effects:getEffectiveGain()-0.2)<0.001)
local voice=await(Audio.play('audio/horizen-tone',{bus='effects',volume=0.5},owner))
master:setMuted(true)
```

Optional `parent` selects an existing live bus by name; the parent relationship is immutable and at most eight buses deep. Existing 32-bus and 128-voice limits remain. Gain multiplies local gain by every ancestor gain, with mute at any level yielding zero. `getEffectiveGain` and `getParent` expose the derived gain and live parent handle (nil at the root); `getVolume` remains the local gain. Volume changes, muting and fades flow through the original native voice gain updates. Parent disposal closes dependent buses and their voices even when allocated in separate scopes. Existing authored AudioMixer routing is independent. This remains logical gain control, not a generated AudioMixer/DSP graph, native side-chain compressor or voice chat system.

## Runtime mesh topology replacement

```lua
mesh:replaceTopology({vertices={Vector3.new(0,0,0),Vector3.new(2,0,0),Vector3.new(2,2,0),Vector3.new(0,2,0)},triangles={1,2,3,1,3,4}})
assert(mesh:getVertexCount()==4 and mesh:getTriangleCount()==2)
```

Existing `Graphics.bindMesh` handles now accept `replaceTopology(options)` with the same vertex/index/optional UV/normal schema as initial binding. Geometry is fully checked for dense bounded arrays, index validity and finite coordinate bounds before building a detached private native mesh. The candidate is constructed and bounds/normals updated before replacing the MeshFilter reference; failed validation or construction preserves the previous mesh. Triangle counts and bounds reflect the new mesh. The original authored MeshFilter reference is still restored on scope disposal. The old private mesh is destroyed on successful replacement. Character/network hierarchy authority restrictions still apply. Mesh colliders found in the entity hierarchy that reference the private mesh cause replacement to fail; this operation does not recook physics colliders or guarantee safety for arbitrary vendor scripts that retain external references to a private mesh. Only a single triangle submesh is supported; no skinning or custom render passes.

## Item recipe designer

Open **Horizen > Characters > Item Recipe Designer**. Select a registered inventory collection and category, enter a local definition ID, capacity, optional physical instance ID, slot and animator item ID, and select registered visual model/animator/material assets as applicable. Choose None, Melee, Shootable, Magic or Shield. The single-action authoring form provides applicable native parameter fields, and Shootable selects canonical ammunition from the collection, including its exact definition metadata. The editor rejects conflicting local IDs, invalid numeric fields, ambiguous categories, unregistered/subasset references, native gameplay prefabs and malformed instance IDs. Validate and preview generates a data-only schema-1 Lua module and compiles it for syntax without executing it. Export writes that module to the chosen file; register it as a script Addressable in the usual project workflow.

```lua
local recipe=require('items.sword')
for _,definition in ipairs(recipe.definitions) do
    actor.inventory:importDefinitionRecipe(definition)
end
assert(actor.inventory:validateItemRecipe(recipe))
local item=await(actor.inventory:createItemRecipe(recipe))
```

This authors new character-local equipment, not extraction of arbitrary existing Item Manager configurations. Native character slot compatibility, installed abilities (including Block for shield), Addressable loading and actual construction remain authoritative at runtime. No vendor assets, collections or character prefabs are modified. Dual-perspective models, arbitrary modules, grenade and battery state, attachments, and live item-state editing remain available only through existing supported Lua paths or require further editor work.

## Diagnostic summary and LuaLS

`Diagnostics.getReport()` returns a newly allocated schema-1 table with `engineVersion`, fixed `stats`, and `logCounts` for info/warning/error entries in the bounded recent log buffer. It deliberately excludes message contents, user-defined timing names, checkpoint locals, source paths, credentials and arbitrary game data. In an unambiguous offline Editor VM, **Horizen > Development > Runtime Controls > Export diagnostic summary (JSON)** writes the same fixed statistics and counts in a versioned JSON representation (`metrics` and `logCounts` arrays of named values; Boolean metrics use `isBoolean=true` and 0/1). It does not expose a new network service or arbitrary evaluator. LuaLS generation includes typed declarations for the new binding, keyed list, hierarchical audio and mesh methods, and the diagnostic report. Unreviewed API signatures remain untyped.

## Verification and remaining scope

Run `CompletionThreePriorityNineTests` and the new explicit test in `CompletionTwoPriorityNinePresentationTests`. Run Setup Sample Game and rebuild Addressables before the graphical fixture; exercise actual native UI change dispatch, two-way conflict resolution, audio ancestor mute/fade and scope closure. In the Editor, validate/export a generated item recipe against a real collection, import the module and instantiate it on a compatible character. Verify exported diagnostic JSON and LuaLS in an offline game VM. The retained Python tests cover prior issuer, migration and qualification tools; they do not qualify Unity presentation. Unity compilation and Test Runner execution were not available during packaging. Full UI collections, arbitrary two-way expressions, complete native audio mixer/voice transport, GPU VFX graph and particle sub-emitter authoring, arbitrary renderer topology and full source debugger remain outstanding. Priority 10 (vendor migration/deployment) and Stage 20 are not implemented by this pass.
