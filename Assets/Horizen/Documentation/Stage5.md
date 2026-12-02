# Stage 5 — Dynamic character construction

## Runtime contract

`Character.create(definition [, scope])`, `Character.spawn(address [, options [, scope]])`, and `Character.fromTemplate(address [, scope])` return engine operation tokens. Use `await()` from main or a scheduled task. `Character.attach(entity [, id])` registers an existing UCC entity without creating another native object. Obtain existing entities through `Entity.findByName`, scene roots, or existing entity handles. The character handle is the same opaque table as the entity handle, so entity scripts, subscriptions and hierarchy queries continue to work. Entity lifetime (`isAlive`) is distinct from UCC health/liveness (`isCharacterAlive`). No parallel locomotion, health or inventory simulation is introduced.

```lua
local npc = await(Character.create({
    id = "guard",
    name = "Guard",
    controller = "ai",
    model = "characters/models/guard",
    animator = "animations/guard",
    perspective = "firstPerson",
    position = Vector3.new(0, 1, 0),
    health = true,
    standardAbilities = true,
    inventory = {
        collection = "items/collections/default",
        itemSetRule = "items/rules/default"
    },
    slots = {{path = "Guard/Armature/RightHand", id = 0}},
    navigation = true,
    colliderMaterial = "physics/character",
    movingPreset = "states/moving",
    moveTowardsPreset = "states/move-towards"
}))
assert(Character.find("guard") == npc)
npc:teleport(Vector3.new(3, 1, 0))
npc:deactivate()
npc:activate()
Character.destroy(npc)
```

All addresses in the example except the separately documented sample are game-supplied. This definition requires an appropriate rig, animator controller, item assets, bone paths, navigation data and UCC configuration. Stage 5 does not implement movement commands or gameplay inventory operations; those are Stages 6 and 7.

### Definition fields

| Field | Default | Meaning |
|---|---|---|
| `id` | generated `@<entity-id>` | Unique game-local string; `@` prefix reserved. |
| `name` | `Character` | Native GameObject name. |
| `controller` | `ai` | `ai`, `lua` (manual AI-style native setup), or `player`. |
| `perspective` | `firstPerson` | `firstPerson`, `thirdPerson`, `both`; availability is checked against installed UCC movement types. |
| `startingPerspective` | first supported perspective | Initial perspective. |
| `model`, `animator` | omitted | Addressable visual prefab and optional animator controller; uses prefab's root animator controller when omitted. |
| `models` | empty | Array of `{model, animator}` instead of single model. |
| `input` | omitted | Addressable InputActionAsset, required for player; must contain `Gameplay` map. |
| `position`, `rotation` | zero, identity | Initial world transform. |
| `active` | true | Final activation state. Native runtime assembly activates temporarily while UCC initializes. |
| `health`, `standardAbilities` | true | Native health/respawner and standard ability components. |
| `inventory` | false | Boolean or `{collection, itemSetRule}`. |
| `itemCollection`, `itemSetRule` | omitted | Addressable UCC ItemCollection and ItemSetRuleBase, required with inventory. |
| `ik`, `footEffects`, `navigation` | false | Native feature flags; IK and foot effects need compatible animated models; navigation requires AI or Lua controller and game NavMesh data. |
| `firstPersonItems` | false | Native first-person item support, requires inventory. |
| `slots` | empty | Array of `{path, id}`; path relative to character root, empty means root. Use distinct leaf parents; native ItemBuilder reuses an existing descendant slot. |
| `arms` | empty | Array of `{model, animator, modelIndex}`; zero-based model index, 0 for model-less root. Requires installed first-person support. |
| `colliderMaterial`, `invisibleMaterial` | omitted | Explicit Addressable physics and perspective materials. |
| `movingPreset`, `moveTowardsPreset` | omitted | Addressable locomotion PersistablePreset for Moving and MoveTowards states. |

`components` can also contain `health`, `inventory`, `ik`, `footEffects`, `standardAbilities` and `navigation` flag overrides. Unknown movement/combat configuration is not a Stage 5 API. Dynamic ragdoll generation and network creation requests are rejected rather than silently enabled. `Character.spawn` accepts `id`, `name`, `position`, `rotation`, and `active` in options. Spawn requires a prefab with UCC locomotion on its root; it clones the loaded prefab instead of using Addressables.Instantiate to allow controlled activation. It keeps the prefab asset lease until entity teardown.

### Registry and lifetime

- `Character.find(id)`, `findByName(name)`, `exists(id)`, `getAll()`, `getPlayers()`, `getNPCs()`, `destroy(handleOrId)`.
- Character handle: `getCharacterId()`, `getController()`, `isCharacterAlive()`, `activate()`, `deactivate()`, `teleport(position [, rotation])`; existing Entity APIs remain available. Use `teleport` rather than raw transform setters for native locomotion position changes. Player possession and movement input are later stages.
- `Events.on("character.created", callback [, scope])` uses the existing deferred global event queue. Prefabs and attached entities are classified by the native locomotion handler; Lua-controlled characters remain separately classified as `lua`.
- Character ID reservations are released on failure/cancellation. Required assets load into a construction scope; successful leases transfer to the entity scope. A failed operation closes the staging scope and requests destruction of any partially assembled entity. An explicit cancellation does not stop already-running native Addressable I/O but releases its request. Scene unloading, owner scope closure, entity destruction and application shutdown invalidate handles and release resources. The native object may be destroyed on the next lifecycle dispatch/frame, consistent with Stage 3.
- Construction is synchronous once asset loads finish, so there is no Lua reentry during the native builder passes. UCC's runtime builder uses a global temporary CharacterInitializer and initializes some components against an active root; the factory rejects an already active external initializer. This is not an inactive-only builder. Runtime callbacks and late-added item/arms components need real Unity qualification.

## Editor workflow

Create **Assets > Create > Horizen > Character Template**, populate the shared definition with explicit Addressable addresses, then use **Validate Definition**, **Create Scene Character**, or **Register Addressable Template**. The inspector uses the same `CharacterAssembler` native construction pipeline. Registration uses `characters/templates/<asset-name>`. The runtime can load it via `await(Character.fromTemplate("characters/templates/Guard"))`. Templates are copied before use. Existing Opsive editor managers are not modified. The editor's resolver requires explicitly registered local Addressable entries (not labels or implicit folder entries). Template validation verifies configuration and asset types, not animator graph behavior.

## Coverage and boundaries

| Character Manager operation | Stage 5 route |
|---|---|
| Dynamic construction from model assets | `Character.create` / shared assembler |
| Complete character prefab | `Character.spawn` |
| Existing scene character | `Character.attach` |
| Configuration template | `CharacterTemplate` / `Character.fromTemplate` |
| Essentials, movement types, animator, colliders | Opsive CharacterBuilder |
| Standard abilities, health, inventory, IK, effects, navigation | Opsive BuildCharacterComponents |
| Item slots and first-person arms | Opsive ItemBuilder |
| Default locomotion presets and collider material | Explicit Addressable asset references |
| Animator parameter/controller generation | Pre-authored compatible controller; not generated in player |
| Ragdoll generation | Pre-authored prefab; dynamic generation not implemented |
| Arbitrary existing-character reconfiguration, copied editor template components, full third-person renderer filtering, editor window replacement | Partial/not implemented; future native adapters and authored prefabs |
| Possession/camera, gameplay abilities, inventory, combat, Unity Behavior, NGO | Later stages |

The inspected repository defines FIRST_PERSON_CONTROLLER, not THIRD_PERSON_CONTROLLER. First-person Combat is the default. Third-person Adventure is resolved only if that type is installed; optional third-person builds need appropriate UCC configuration and linker preservation. This is not a guarantee of third-person compatibility. UCC layers, collision matrix, animator parameters, input action bindings, rig, camera and scene setup must be valid in the host project. Stage 5 does not change ProjectSettings or vendor packages. Existing UCC/Photon dependency symbols remain until the planned networking migration; Horizen adds no direct Photon API.

Source basis: repository commit `3e71093811aadfde62387bc3ad0ce0365026dd20`, especially `Runtime/Utility/Builders/CharacterBuilder.cs`, `ItemBuilder.cs`, `Runtime/Game/CharacterInitializer.cs`, `Runtime/Character/UltimateCharacterLocomotion.cs`, `Editor/Managers/CharacterManager.cs` in `Packages/com.opsive.ultimatecharactercontroller`, and `StateManager.cs` / `State.cs` in `Packages/com.opsive.shared`.
