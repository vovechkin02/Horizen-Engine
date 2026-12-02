# Completion pass 3 — Priority 3: Physical items and native combat authoring

Engine 0.19.23. Baseline: supplied 0.19.22 Priority 2 archive. All files remain within `Assets/Horizen`; previous asset GUIDs and item/character/world recipe schema numbers are retained. Existing legacy single-definition item recipes continue to work. No external vendor packages or project settings are modified.

## Identified physical items

The native UCC inventory tracks an aggregate amount by `IItemIdentifier`, with individual native `CharacterItem` objects addressed by definition and slot. Horizen now supports an explicit physical item mode, using one native object per occupied definition/slot and one unit of native quantity per item. This does **not** add a second quantity database or simulate a separate inventory. Every read/capture/mutation checks the native valid item roster against its aggregate quantity. Use a character-local generated definition (not a shared collection ItemType) with capacity sufficient for the number of instances. Distinct physical instances of the same definition can occupy different native slots. Multiple physical objects of the same definition in one slot are not supported by this native representation.

```lua
local rifle = actor.inventory:createDefinition({
    id=7523, name="PhysicalRifle", capacity=2,
    categories={actor.inventory:getCategories()[1].name}
})
local first = await(actor.inventory:createInstance({
    definition=rifle, slot=0, instanceId="left-rifle",
    model="prefabs/priority-two-item",
    actions={{type="Shootable",ammo=ammunition,clipSize=12,ammoDrop="Nothing"}}
}))
local second = await(actor.inventory:createInstance({
    definition=rifle, slot=1, instanceId="right-rifle",
    model="prefabs/priority-two-item",
    actions={{type="Shootable",ammo=ammunition,clipSize=12,ammoDrop="Nothing"}}
}))
assert(first.instanceId == "left-rifle")
assert(actor.inventory:getAmount(rifle) == 2)
assert(#actor.inventory:getInstances() == 2)
```

`createInstance(options)` takes the existing construction options and an optional `instanceId`; omission generates a GUID string. IDs are 1–96 ASCII letters, digits, dots, underscores or hyphens. IDs are unique within an inventory, not globally across the game. `createItem`, `makeItemRecipe` and `createItemRecipe` also support explicitly supplied IDs. Quantity must be one per identified item. A definition cannot mix identified physical items with ordinary stack/legacy quantities. Physical definitions cannot be used as ammunition or default loadout entries. Native definition-only world drops and consumable/toggled (Throwable/Usable) physical instances are deliberately excluded. The old APIs remain available for legacy equipment, consumables and ordinary stacks. Native death/removal logic outside the engine can still invalidate a physical roster; the adapter rejects divergent native state rather than inventing quantities. Full death-drop persistence and recovery require a separate world-drop adapter.

| API | Contract |
|---|---|
| `inventory:createInstance(options)` | Asynchronous native generated item construction; returns a snapshot including instance ID. |
| `inventory:getInstances()` | Stable-ID sorted snapshots of currently valid physical items. |
| `inventory:getInstance(id)` | Snapshot of an owned instance; errors for absent/stale ID. |
| `inventory:exportInstance(id[,includeState])` | Portable item recipe including its instance ID. |
| `inventory:captureInstance(id)` | Portable native idle state with instance ID and per-item quantity one. |
| `inventory:restoreInstance(id,state)` | Restore compatible native idle state only to the matching instance. |
| `inventory:removeInstance(id)` | Remove an idle unequipped instance without consuming sibling items or reserve ammunition. |
| `inventory:transferInstanceTo(character,id)` | Reconstruct the same portable identity in a distinct inventory and remove its original only after destination restoration. |
| `inventory:equipInstance(id[,group[,immediate]])` | Select a unique valid native set containing the item at its slot; ambiguous sets require explicit `equipSet`. |

The existing snapshots retain `amount` as the native aggregate definition amount for compatibility; identified snapshots also include `instanceId` and `instanceAmount=1`. State envelopes use per-item `amount=1`. The `instanceId` field is optional in schema 1 and absent for legacy item recipes. A serialized identified state cannot be applied to a different ID or slot. Capture/restore require the existing idle-state adapters (native SimpleClip/ItemAmmo for weapons and supported action/attribute layouts). Ordinary add/pickup/remove/setAmount/clear reject ambiguous physical mutations; remove physical instances explicitly. For new identified construction, engine inventory notifications are suppressed during the synchronous staging/rollback block, and an item-added snapshot plus changed aggregate amounts are emitted after commit. Native external callbacks and native inventory state are not globally transactional.

```lua
local state=actor.inventory:captureInstance("left-rifle")
state.actions[1].clipRemaining=7
actor.inventory:restoreInstance("left-rifle",state)
local recipe=actor.inventory:exportInstance("left-rifle",true)
-- The destination must have imported the same local definition recipe and resolved the shared ammo definition.
await(actor.inventory:transferInstanceTo(other,"left-rifle"))
assert(other.inventory:captureInstance("left-rifle").actions[1].clipRemaining==7)
```

Transfer checks that the source has not changed while destination assets load. The destination is constructed and restored first, then the selected source is removed using native slot-specific quantity removal and exact native object unregister, without removing associated reserve identifiers. Source and destination scopes are linked for cancellation. Same-definition sibling rosters are verified, sibling idle state is preserved during construction, and rollback attempts to restore affected state/quantities. Native cleanup failures are reported; the engine cannot make vendor events or external callback side effects transactional. Visual roots created for identified items are tracked for removal. Presentation asset leases remain retained in character scope until teardown to respect vendor object lifetime. The existing `transferRecipeTo` delegates to instance transfer when the item has an ID. For legacy single-slot equipment, previous behavior remains unchanged.

## Integration with persistent characters and worlds

Offline `Character.captureState`, `restoreState`, `cloneLive`, `rebuildLive`, and `WorldArchive` now capture one recipe and state per native instance. Same-definition repeated items require distinct slot/ID pairs; duplicate IDs, duplicate slots, mixtures of legacy and physical items and duplicate reserve definitions fail preflight. Restoration reuses the existing per-item construction pipeline and exact aggregate equipment/stack checks. Stable IDs are inventory-local and preserved in a cloned character; games requiring global unique identity should allocate a new ID when creating an independent non-stateful recipe. The existing bounded loadout limit of 16 physical recipes remains. The network blueprint validator and private server recipe capture/restore support the extended roster, while server-owned initial construction remains subject to the existing recipe permit. Public observer descriptions redact instance IDs and state. No new client mutation path or runtime multiplayer item spawning is exposed. The public visual carrier still does not reconstruct native item models.

### Persistent generated exact-slot equipment rules

Offline snapshots now optionally include `itemRules`: installed native generated `ItemTypeItemSetRule` objects in native group order, each with name, group/category identity, explicit slot and portable definition recipe. Removed rules are excluded. Restore validates the destination categories, resolves/imports definitions, reconstructs the exact native rules, and verifies their roster before selecting the saved native equipment sets. Old snapshots without this field remain valid. Runtime Addressable/authored rule insertion, arbitrary native item-set rule subclasses and runtime changes to baseline authored rules are not captured. Native rule order is preserved for the supported generated rules; existing baseline collection rules must match. Network recipe blueprints still do not contain runtime equipment rules.

```lua
actor.inventory:createSet({name="PhysicalPair",group=0,items={
    {slot=0,item=rifle},{slot=1,item=rifle}
}})
local checkpoint=Character.captureState(actor)
local restored=await(Character.restoreState(checkpoint,{id="restored"}))
```

## Detached recipe authoring and gameplay attachment composition

`inventory:editItemRecipe(recipe,changes)` constructs a validated detached recipe from an existing portable recipe. It supports name, model/animator addresses, third-person model/animator, attachments, actions, instanceId, slot and animatorItemId. Changing a stateful recipe's action structure, ID or slot requires explicit `clearState=true`. Native dependency and layout validation remains authoritative during construction. Existing item recipe validation requires the referenced definitions to be resolved in the inventory.

`inventory:applyAttachmentRecipe(recipe,{visual,overrides[,clearState]})` appends a visual mount definition and absolute gameplay action-field overrides. The optional overrides use zero-based action indices. They compile into the resulting native construction options, not additive modifiers repeatedly applied on restoration. The caller's recipe is unchanged. Supported fields are action-specific: shootable damage/spread/useRate and hitscan range or projectile speed; melee damage/useRate and overlap radius/offset; magic damage/range/useRate/radius; throwable damage/useRate/velocity; shield absorption/requireAim/absorbExplosions; usable useRate. Reject fields not applicable to the selected native action. Overrides require no conflicting explicit module patches on that action. This is a detached construction/reconstruction mechanism, not hot attachment switching on an initialized native action.

```lua
local upgraded=actor.inventory:applyAttachmentRecipe(recipe,{
    visual={prefab="prefabs/scope",path="Mount",perspective="both"},
    overrides={{action=0,properties={spread=1.5,damage=20}}}
})
```

Native module patches can now include an optional `type` (simple or fully qualified native type name) in addition to group/index/properties. Configuration verifies the expected type before mutating native properties; new recorded live module patches include the full native type. Existing untyped patches remain compatible. Arbitrary module creation, deletion, reordering or enabling unverified native modules is not implemented.

## Expanded native combat configuration

Native MagicAction supports `magicMode` (`Raycast`, `SphereCast`, `OverlapSphere`), `radius`, `magicMaxHits` (1–128), `magicLayers` (signed Unity layer mask), and `magicTrigger` (native QueryTriggerInteraction name). The action constructs a native PhysicsCast module; it does not use a parallel Lua raycast damage system. Existing continuous-cast options remain available.

```lua
local magic={type="Magic",magicMode="SphereCast",range=20,radius=0.4,
    magicMaxHits=8,magicTrigger="Ignore",damage=15}
```

Throwable actions can declare `expectedFuse` (0.01–600 seconds) when the Addressable projectile is an authored native UCC Grenade. Construction verifies the actual native `Grenade.Lifespan` matches the declared value. This is an asset contract, not a new fuse implementation or a mutation of a shared projectile prefab. The grenade's authored native destruction, explosion, collision and pooled lifetime remain authoritative. Complete runtime grenade/explosion construction, projectile replication, melee combo graphs, arbitrary magic cast/effect modules, advanced shield rules and full authored-item extraction are still outstanding.

## Qualification

Four new Unity test declarations (two EditMode and two explicit PlayMode) cover portable identity validation, previous manifest compatibility, multiple native slot items, distinct magazine state, character snapshot round trip, generated rules, per-instance transfer/removal, attachment composition and native magic configuration. The added sample fixture `prefabs/completion-three-dual-slot-arms` is generated by **Horizen > Setup Sample Game**. Rebuild Addressables before running the explicit native tests. Qualify item-specific removal, sibling state preservation, rule ordering, equipment convergence, rollback and server recipe privacy against the actual UCC package. No Unity executable or native C# compilation toolchain was available during delivery; C# structural and Lua syntax checks are not runtime tests.

Remaining Priority 3 work: same-slot duplicate native items, complete arbitrary authored equipment persistence, physical world pickups and death drops, live attachment switching, arbitrary native action/module construction, comprehensive melee combos, full explosive/projection authoring, native item recipe visual editor, and complete runtime qualification. Implementation is partial relative to the original Item Manager parity requirement.
