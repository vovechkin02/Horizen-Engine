# Completion pass 3 — Priority 8: World and gameplay persistence

Version 0.19.28, based on the supplied 0.19.27 archive. No files outside `Assets/Horizen` are changed. No NGO wire layout changes are needed (protocol 25 remains current).

## Multi-scene archives and current character state

```lua
local snapshot = WorldArchive.capture({
    multiScene = true,
    entities = {player = player, warehouse = warehouse, objective = objective},
    data = {round = 3}
})
WorldArchive.save("campaign", {multiScene = true, entities = {player = player, warehouse = warehouse, objective = objective}})
local world = await(WorldArchive.restore(snapshot))
```

`multiScene=true` selects internal archive schema 2, with an explicit map of up to eight scenes and a selected active scene. Stable entity IDs remain globally unique within a roster (128 maximum), each entity row names a scene, parents and physical joints must remain in the same scene, and supported graph references may cross scenes. The manifest includes the active scene even if no entity belongs to it. Scene keys derive from managed Addressable addresses or unique loaded native scene paths/names. The active scene identity and manifest must agree. Duplicate and missing scene sources and cross-scene relationships are rejected before construction. For a single-scene schema-2 archive use `liveState=true`; `multiScene` implies `liveState`.

Restoration resolves already-loaded scenes, loads missing managed Addressable scenes in sequence, validates their identities, and selects each candidate's target native scene before creating its entities. Unmanaged scenes must be loaded beforehand and their identity must be unambiguous. It uses a game-owned scope for cross-scene reconstruction, not a scope bound to one managed scene. It temporarily changes the active scene, keeps successfully loaded scenes open, and returns to the archived active scene at commit. These native temporary selections are not individual `Scenes.activate` lifecycle calls. Existing managed scene loading callbacks and native Unity lifecycle events can still observe changes. Do not change scenes concurrently. On failure the candidate scope is closed, previous active scene is restored where still available, and newly loaded managed scenes are drained using the existing scene service. Closing a restored world closes the entity roster and its resources, not successful scene loads. Managed scene unload links cancel the entire world scope. Unmanaged scene lifecycle is externally managed. Cross-scene isolation/physics modes and scene asset changes are not serialized.

Schema 1 input remains accepted. Default capture retains the legacy single-scene character envelope for callers that inspect `items`, `stacks`, and `attributes` directly. New captures may include optional native/physics fields; they are readable by this release but not guaranteed readable by an older engine. The atomic `WorldArchive.save` record envelope still uses record schema 1; its data is an internal schema-1 or schema-2 archive.

Schema 2 character rows contain `live`, the existing CharacterLiveState snapshot, instead of the older source/loadout/attributes fields. It retains current native recipe configuration, root mass/scale/layer, health and attribute update settings, fall and respawn configuration, current native capability order and enablement, model and movement selection, supported generated item recipes, instance identities, independent magazines, reserve stacks and equipment rules. World archive capture is permitted to include registered Lua components separately from the native snapshot. Individual Character.captureState remains strict about attached Lua components. Character restore reuses the live reconstruction path without publishing the individual candidate, then the entire roster is published using the existing deferred event batch. It requires idle living characters; dead/ragdoll/active capability state, arbitrary native item state and runtime presentation overrides are not serialized. Native actors may initialize and simulate during staged loading; engine discovery and Lua component dispatch remain gated, but this is not a fully transactional native simulation snapshot.

## Native components and authored prefab patches

Generated ordinary entities may contain Light components, which are reconstructed without external assets. Supported fields: type, enabled, RGB color, intensity, range, spot angle, shadow mode, shadow strength and culling mask. Prefab roots and authored descendants record local transforms, activation, layer, light values and renderer enabled flags. Stable descendant paths use unique slash-free sibling names, with exact hierarchy/component roster checks before applying. Independently registered children are excluded and reconstructed by their own entity row; newly added untracked children or incompatible authored asset changes cause failure rather than guessing. Maximum 128 native patch transforms per root, eight lights and sixteen renderers per transform. Renderer materials/mesh edits, arbitrary component properties, animation graphs, camera resources, asset references and Unity scripts are not serialized. Prefab collider/asset configuration still comes from the authored asset; untracked descendant bodies/joints are rejected.

## Advanced physics

Ordinary bodies retain the previous root Rigidbody/Rigidbody2D snapshots. Generated colliders additionally support single-path polygons, edges without adjacent-point overrides, 2D capsules and readable single-submesh convex meshes (255 vertices, 255 triangles). Mesh validation rejects invalid indices, degenerate triangles and coplanar convex geometry before native construction. Private reconstructed meshes and physics materials are scope-owned. For generated 3D colliders the material stores static/dynamic friction, bounce and combine modes; 2D materials store friction and bounce. Arbitrary nonconvex meshes, multipath polygons, extended edge settings, authored collider modifications and arbitrary physics solver/contact histories are not serialized.

Root FixedJoint, HingeJoint, SpringJoint and ConfigurableJoint configurations are now supported, up to 16 per entity. Stable connected-body IDs refer only to roster members with 3D bodies in the same scene; a nil connected endpoint denotes world anchoring. Hinge limits/motors/springs, spring distances, break thresholds, anchors and mass scaling are persisted. Configurable joints include six motion modes, limit/spring configuration, six native drives, targets and projection. Reconstructed joints are linked to both endpoint lifetimes; deleting either endpoint releases the joint. The native solver's transient impulses and exact constraint warm-start state are not captured. 2D joint configurations are still unsupported.

Generated active articulation hierarchies can be captured in Play Mode. Each link must be an explicit stable entity with the immediately preceding articulation parent in the roster. Capture includes root immovability, gravity, damping/mass/friction, link type and lock configuration, anchors, three drive configurations, and reduced-coordinate positions and velocities. Root velocity is retained for movable roots. Restore creates parent-first native articulation bodies on inactive candidate hierarchies, then applies coordinates after activation and verifies native degree counts. Articulations in authored prefabs, inactive hierarchies, mixed ordinary-body trees, unsupported joint configurations and arbitrary solver state remain unsupported. Native physics convergence requires target qualification.

## Server-private selected variables

```lua
local checkpoint = Network.Recipes.captureWorld({
    characters = {red = redCarrier, blue = blueCarrier},
    variables = {"match.score", "match.secret", "match.target"},
    data = {round = 4}
})
Save.write("server-world", checkpoint, 1)
```

The optional `variables` list selects at most 32 existing server-written public or server-only variables and produces a schema-2 server recipe archive. Owner-only variables are rejected, so old peer IDs and private per-peer state are not inherited. Typed values use existing wire validation and size limits. For an explicitly typed networkObject variable, the saved value is a stable character key instead of a transient NGO ID; after the roster has been rebuilt, that key resolves to its newly allocated carrier. Object references outside the recipe roster are rejected. Plain Lua tables remain plain values: the game is responsible for not embedding transient IDs or credentials in them. Preserve the original read permission; server-only variables never use public replication. Validate capacity and names before reconstruction, revalidate before insertion, and roll back newly inserted values and candidate simulations if the batch fails. Existing variable names are never overwritten. This does not make native NGO spawn visibility atomic, restore arbitrary authored network objects, reconnect tickets or host ownership, or provide automatic host migration. The previous schema-1 recipe archive remains supported. The game may store explicit tactical match metadata in `data` and reconfigure its match before calling `Deathmatch.restoreCheckpoint`.

## Verification

Run all retained tests and the new `CompletionThreePriorityEightTests` / `CompletionThreePriorityEightWorldTests`. The latter includes loaded multi-scene placement, cross-scene blackboard references, native live-character and Lua-component reconstruction, generated articulation reconstruction and an explicit native server variable test. Rebuild sample Addressables for the explicit server fixture. Qualify managed Addressable load cancellation, prefab path/roster validation, actual native joint/mesh cooking, articulation dynamics and observer permissions in the target Unity project. Packaging checks are static; Unity compilation and Test Runner are unavailable in this environment.

The following remain outstanding: general authored native object/animation state, active/dead/ragdoll characters, arbitrary physics solver snapshots and 2D joints, native Lua/AI coroutine suspension state, arbitrary replicated world objects, cloud/distributed storage, and complete native atomic reconstruction. These are not represented by empty placeholder implementations.
