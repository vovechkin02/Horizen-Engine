# Completion pass 2 — Priority 5: replicated recipe content

Engine 0.19.15 extends server-authoritative multiplayer with portable character and generated-item reconstruction. It does not change NGO prefab layout at runtime, and does not create a second gameplay simulation on clients.

## Architecture

Register the same authored visual-only carrier prefab on every peer before starting the session. The carrier has one root NetworkObject and NetworkRecipeProxy, transforms, mesh filters and renderers only. Run Horizen > Setup Sample Game to generate the sample carrier and register its Addressable address `network/prefabs/recipe-carrier`; rebuild Addressables for each peer. A carrier cannot be the automatic player prefab or be spawned through Network.spawn. Native simulation runs on an engine-owned local UCC character constructed by the server. A narrow internal permit authorizes construction, inventory restoration and capture only for that actor in that session. Ordinary Lua character/item construction is still restricted in multiplayer.

```lua
await(Network.registerPrefab('recipe', 'network/prefabs/recipe-carrier'))
-- Start/join the session and await readiness on each peer first.
-- Server only:
local blueprint = {
    schema = 1,
    carrier = 'recipe',
    character = Character.makeRecipe({controller='ai', health=true})
}
local carrier = await(Network.Recipes.spawn(blueprint))
local simulation = Network.Recipes.getSimulation(carrier)
local snapshot = Network.Recipes.getSnapshot(carrier)
```

The blueprint must use a generated, active AI/Lua character recipe (no authored character prefab, player controller, or custom native capabilities). Optional `items` contains up to 16 portable generated item recipes, `stacks` contains up to 32 `{definition=definitionRecipe, amount=integer}` entries, and `attributes` up to 32 `{name,min,max,value}` entries. Definitions must resolve with matching identities and capacity; generated native world drops are rejected. Reserve stacks are restored after equipment construction. The private envelope is limited to 64 KiB and the public description to 18,000 bytes. `validate` checks the portable envelope, not all native asset dependencies or module behavior; native reconstruction performs additional validation. Failures and cancellation dispose the candidate lifetime. The local candidate is initialized before carrier publication and can execute native initialization before commit.

## Public observer data and late join

NGO replicates a bounded list of base64 chunks and a SHA-256 digest. Receivers wait for a matching digest before presenting the carrier or returning the portable description. The digest detects inconsistent content; it is not independent server authentication. The public description is immutable for that spawn and excludes item `state`, reserve `stacks` and live `attributes`. Construction options and asset addresses are public, including initial configuration and amounts declared in construction data; do not place secrets in recipes. A server-sampled snapshot (up to 10 Hz) provides pose, active/alive/grounded/moving, health, movement type and equipped IDs. Equipment overflow is flagged rather than returning a truncated roster. NGO initial NetworkVariable/NetworkList state supplies late joiners. `network.recipeReady` is emitted after the description becomes available to the Lua protocol. Remote clients render the authored carrier, not the reconstructed UCC model, and do not simulate native combat or inventory. Games can consume descriptions for their own presentation. Native animation, model and projectile replication are not supplied by this carrier.

## API

| Network.Recipes API | Semantics |
|---|---|
| validate(blueprint) | Portable envelope validation, no asset loading |
| spawn(blueprint[, scene]) | Server coroutine; construct, restore and publish a carrier |
| getAll() | Discover spawned recipe carriers |
| getRecipe(carrier) | Public construction description, nil until verified |
| getSnapshot(carrier) | Public pose and sampled state |
| getSimulation(carrier) | Server-only local simulation handle |
| capture(carrier) | Server-only idle portable checkpoint |
| despawn(carrier) | Dispose native actor and carrier lifetime |
| reserveIdentity(carrier, subject, policy[, ttl]) | Reserve logical possession for an admitted subject (seconds, default 300, maximum 3600) |
| reclaim(peer) | Explicit server action to assign the reserved avatar to an admitted peer |
| releaseIdentity(subject) | Remove reservation, not current possession |

The scene argument is an existing loaded synchronized NGO build scene, not a synchronized Addressable scene. Existing Network.Characters discovery and snapshots remain for authored native network characters. Its validated server command path and Network.Control logical possession/intent path also accept recipe carriers, resolving their actual server simulation. The assigned client follows the carrier; the existing private weapon HUD path supplies supported magazine and reserve information. No native ownership transfer is supported. Ordinary offline-only mutation APIs are not enabled on these actors. Reservations are bounded and session-local, pruned on expiry, identity revocation/roster loss, despawn and shutdown; they do not authenticate a player independently.

## Checkpoints

```lua
-- Server: revoke possession and wait for idle state first.
local checkpoint = Network.Recipes.capture(carrier)
Save.write('recipe-checkpoint', checkpoint, 1)
Network.Recipes.despawn(carrier)
local restored = await(Network.Recipes.spawn(checkpoint))
```

Capture requires a live, active, idle simulation, without current possession or active abilities/effects. Supported generated equipment and reserve stacks are recorded along with attribute values and reconstructible character configuration/placement. Native state unsupported by the item adapter is rejected. This is not a whole-session save, full live inventory reconstruction, automatic reconnect restoration, or host migration. Item recipe construction after spawn is not exposed; build loadouts before spawn or reconstruct a new actor. Existing canonical loot operations remain bounded. Full AI integration for recipe actors is deferred to the AI completion priority.

## Qualification

Run Setup Sample Game and rebuild Addressables. Run CompletionTwoPriorityFiveTests and CompletionTwoPriorityFiveNetworkTests alongside retained suites. The host test constructs a generated rifle, restores clip and reserve state, verifies public redaction, captures and respawns, and checks teardown. Verify independently on two peers: same prefab registration, late join with existing carriers, hide/show, transform updates, digest readiness, server-only simulation, logical possession and action intents, private HUD, reconnect with verified admission and explicit reclaim, scene unload and interrupted construction. Test dedicated server and IL2CPP. Existing vendor ingress issues and independent UGS identity verification remain unresolved. Do not treat this implementation as production authorization for public untrusted multiplayer.

Static packaging checks do not establish native compilation, Unity execution, network transport behavior or performance. Unity compilation and Test Runner were unavailable during delivery.
