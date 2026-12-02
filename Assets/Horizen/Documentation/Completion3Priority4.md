# Completion pass 3 — Priority 4: Dynamic multiplayer presentation and content

Engine 0.19.24 extends the server-owned recipe carrier implementation in 0.19.23. The existing native UCC simulation remains authoritative. Observer presentation is local, visual-only, and does not create a second inventory, character controller, damage receiver, or physics simulation. All source changes are inside Assets/Horizen.

## Compatibility and preparation

**Rebuild both clients and servers from this version.** The carrier adds NGO network variables for visual topology and sampled animation, and the managed network configuration now uses protocol version 24. Older players are not wire-compatible. Previous game manifests and private recipe schema 1 remain accepted. Run Horizen > Setup Sample Game again and rebuild Addressables for the new fixtures.

## Presentation replication

The server samples the active generated native model, its root transform, and equipped generated third-person item visuals at 10 Hz. The body uses its recorded construction model and controller addresses, rather than guessing an Addressable from a GameObject name. Equipment and attachments retain their actual native relative mounts and local transforms. The initial `getRecipe` description remains immutable; `getPresentation` describes the current observer presentation instead.

```lua
local presentation = Network.Recipes.getPresentation(carrier)
if presentation.status == "ready" or presentation.status == "server" then
    Log.info(presentation.body)
    for _, item in ipairs(presentation.equipment) do
        Log.info(item.model)
    end
end
```

The result includes status (`fallback`, `loading`, `ready`, or `server`), visual digest, body address, equipment slot/model/mount and attachment count, animation parameter count and ragdoll bone count when available. The new presentation messages do not contain physical instance identifiers, reserve ammunition, magazine counts, or private item state. Existing public initial recipe and snapshot contracts are otherwise unchanged.

The client loads Addressable resources in a carrier-owned scope and constructs an inactive candidate. Generation checks prevent a stale load from replacing a newer topology. Failed/missing assets, invalid mounts, unsupported models or oversized descriptors leave the authored carrier fallback visible. The previous candidate is disposed on topology change, despawn, and disconnect. Limits: 32 tracked client visuals, four concurrent loads, a 30-second loading deadline, 16 equipped slots, 64 total visual parts, 512 transforms per part and 4090 UTF-8 bytes per descriptor. These bounds intentionally favor a small predictable presentation protocol over arbitrary prefab replication. The local observer root is not a registered gameplay entity.

Visual prefab sources must be authored Addressable GameObjects containing only Transform, MeshFilter, MeshRenderer, SkinnedMeshRenderer, Animator, and LODGroup components; no missing components, physics, network components or scripts. At most one Animator per part. Animator root motion and animation events are disabled and StateMachineBehaviours are rejected. Provide clean visual prefab assets for shared native model/equipment sources; gameplay components added by native server construction are not replicated. Animator controllers and other referenced assets remain trusted authored content, not a general sandbox for untrusted Unity assets. Mounts must be uniquely resolvable within the relevant body or item root. An invalid equipment asset can fall back the entire presentation rather than show partial equipment.

Body animator sampling transfers up to 32 float/integer/Boolean parameters and eight layers (state hash, normalized time and weight). State corrections are applied only for matching visual digests and compatible local controller parameters/states. Trigger delivery, transition blending, exact timing and item animator synchronization are not guaranteed. When the native ragdoll ability is active, a bounded set of up to 24 rigidbody bone local poses is sampled, and matching visual bones are driven without client physics. Larger/ambiguous rigs omit the pose sample. The body animator is re-enabled and saved local bone transforms restored on return from a sampled ragdoll. Clients smooth sampled carrier transforms with exponential interpolation and snap for initial or large (>5 m) movement. No prediction or lag compensation is introduced.

## Dynamic recipe content

`Network.Recipes.addItem(carrier, itemRecipe)` returns an operation and reuses the initial validated native item construction path. It accepts a portable item recipe, not a raw native identifier or arbitrary CLR object. `Network.Recipes.removeInstance(carrier, instanceId)` removes an identified idle unequipped item while preserving sibling instances and reserves. `Network.Recipes.setModel(carrier, index)` selects an existing generated model by one-based index and publishes the resulting presentation; model changes require no physical items to remain in the native inventory. Server-private capture preserves the current model selection (`modelIndex`) and loadout. Previous blueprints without that field remain valid.

```lua
-- Server-only: itemRecipe is an exported portable recipe.
local item = await(Network.Recipes.addItem(carrier, itemRecipe))
Network.Characters.equip(carrier, 7524, 0, true)
-- Later, unequip and wait for native actions to settle before removal.
Network.Characters.unequip(carrier, 7524, 0, true)
await(Time.waitRealtime(0.5))
Network.Recipes.removeInstance(carrier, "observer-item")
```

The simulation must be idle, alive, ready, unpossessed and in a stable scene. Content mutation is a trusted global lifecycle operation, not a client/RPC gameplay permission. Only one construction operation per simulation may be pending; control assignment is rejected while it is pending. The same native recipe permit is rechecked at commit. The 16-item capacity remains enforced. Failed construction follows existing native rollback; imported portable definition metadata may remain cached until the inventory lifetime closes. Equipped, active or unsupported items cannot be removed by this API. There is no arbitrary remote native reflection or client-created UCC item.

## Qualification

The four new EditMode tests cover descriptor limits/validation, ambiguous mounts, rejection of physics-containing prefabs and blueprint model selection/backward manifest compatibility. `Samples/Scripts/network_priority24_qualification.lua` is an opt-in loopback two-process fixture. It uses new clean visual body, item and attachment prefabs created by Setup Sample Game; requires third-person native support. Select `scripts/network_priority24_qualification` as the manifest entry point, retain the development network policy, rebuild Addressables and both players, then run the existing harness:

```sh
python Assets/Horizen/Tools/qualify_players.py --server /build/server/HorizenServer.x86_64 --client /build/client/Horizen.x86_64 --logs /build/qualification-logs --port 18824
```

The fixture exercises late-join body reconstruction, dynamic item creation, equipment/attachment visual changes, unequip and instance removal, private state filtering and client denial of server-only operations. Actual visible rendering, matching authored Animator controllers and ragdoll rigs need separate native qualification, including a graphical client. Static source/package checks do not establish Unity runtime correctness.

## Remaining limitations

No arbitrary authored-character visual extraction, arbitrary topology editing, first-person observer arms, complete item animator/trigger replication, exact ragdoll physics reconstruction, replicated native projectile/impact/pool lifecycle, generic generated multiplayer world object reconstruction or additional synchronized scene authoring. Movement prediction/reconciliation and transport identity/security remain Priority 5 work. This is a bounded partial implementation of third-pass Priority 4, not complete dynamic multiplayer parity. Unity compilation, Test Runner, actual server/client builds and native qualification were not available during packaging.
