# Horizen Engine 0.19.30 — Completion pass 3, Priority 10

Stage 19 adds versioned save slots, persistent Lua data, settings profiles, localization, and runtime/editor development tooling. All delivered files are under `Assets/Horizen`. Existing Stage 1–19 asset GUIDs are preserved. Priorities 1–9 expand the original engine subsystems. Priority 10 corrects cross-system lifecycle and API discovery issues; see [Priority 10](Documentation/Priority10.md), [Lua API guide](Documentation/LuaApiGuide.md) and [binding index](Documentation/LuaBindingIndex.json). Stage 20 remains outstanding.

## Compatibility

- Unity 6000.6.11f1; MoonSharp 3.0.0-beta.1 (repository source); Addressables 2.11.2.
- Repository baseline: `3e71093811aadfde62387bc3ad0ce0365026dd20` (Addressables is already declared).
- Unity Test Framework 1.8.0 is resolved in the previously inspected lock file.
- The runtime directly references the installed Opsive UCC and Shared runtime assemblies and Unity Input System. Stage 11 requires `com.unity.services.multiplayer` (API baseline 1.1.2), with its Services Core and Authentication dependencies. Install it before importing this archive; see Stage 11. Stage 10 also references the installed Unity.Netcode.Runtime and GreedyVox UCC NGO integration assemblies. Stage 14 directly references Unity Behavior 1.0.17, already present in the inspected package lock. No direct Photon or Behavior Designer API is introduced. See Stage 10 for package migration and limitations.

## Upgrade and run

0. Install the Multiplayer Services package through Unity Package Manager (Add package by name: `com.unity.services.multiplayer`, version `1.1.2`). The archive does not change `Packages/manifest.json`.
1. Extract the ZIP into the existing Unity project root, replacing the supplied 0.19.29 files in `Assets/Horizen`. Back up any customized sample manifest or scripts first.
2. Allow Unity to import and compile the project.
3. Run **Horizen > Setup Sample Game** again. It registers `scripts/main`, `scripts/shared` and `scripts/sample_component` (startup label `horizen-sample-scripts`), `scripts/optional` (on-demand module), and `prefabs/horizen-sample`. It creates the empty bootstrap scene and two sample Addressable scenes (`scenes/Stage4LevelA`, `scenes/Stage4LevelB`) if necessary. It creates and registers native sample inventory assets under `Samples/Inventory`. It refuses conflicting addresses or a customized manifest. This explicit editor command updates Unity-managed Addressables settings and default build scene list outside the directory; extracting the ZIP itself does not.
4. Open `Assets/Horizen/Samples/Bootstrap.unity`, then press Play. Use the Addressables Asset Database Play Mode script or build the current Addressables content first.
5. Check the Console for `Started Horizen Stage 19 Sample using Horizen 0.19.28`, `Optional Lua module loaded`, `Stage 4 scene and game flow sample completed`, `Stage 5 character construction completed`, `Stage 6 locomotion, abilities and effects sample completed`, `Stage 7 inventory and loadout sample completed`, `Stage 8 health and attributes sample completed`, `Stage 10 NGO bridge available (offline)`, `Stage 11 Unity session bridge available (offline)`, `Stage 12 character replication bridge available (offline)`, `Stage 13 Lua networking bridge available (offline)`, `Stage 14 native behavior graph sample completed`, `Stage 15 converted core behavior sample completed`, `Stage 16 tactical behavior sample completed`, `Stage 17 Lua behavior sample completed`, `Priority 4 core completion sample completed`, `Priority 5 advanced tactics sample completed`, `Priority 6 reactive graph and checkpoint sample completed`, `Stage 19 persistence and localization sample completed`, `Stage 18 presentation sample completed`, `Lua asynchronous startup completed`, `Lua scheduled task completed` `Sample entity started: Lua Sample Entity`, `Sample component event: hello`, `Sample component destroyed` and `Lua update loop is running`. Exit Play Mode and check the shutdown log. This empty sample demonstrates engine functionality, not a full game level.
6. For a standalone build, build Addressables for the target, and ensure the bootstrap scene is the first enabled scene in the active Build Profile. Unity Build Profiles can override the default scene list.

## Write a game

The bootstrap manifest is `Resources/Horizen/game.json` relative to this folder. Keep it local so it is available before Addressables initialization. Put the entry and module assets in Addressables using unique case-sensitive addresses. Label required modules with the manifest's `scripts.moduleLabel`. The entry chunk returns a game table. `main(context)` is mandatory and may await operations; per-frame and shutdown callbacks may not yield. Ordinary updates begin only once main succeeds.

```lua
local Config = require("config")
local Game = {}

function Game.main(context)
    local scope = Resources.createScope("startup")
    local data = await(Assets.load("data/settings", "text", scope))
    Log.info(Assets.getText(data))
    Resources.close(scope)

    local module = await(Modules.load("optional"))
    Task.start(function()
        await(Time.waitRealtime(1))
        Log.info("Ready")
    end)
end

function Game.update(deltaTime)
    -- Non-yielding game logic.
end

return Game
```

See [Stage 7 specification and API](Documentation/Stage7.md), [Stage 6 specification and API](Documentation/Stage6.md), [Stage 5 specification and API](Documentation/Stage5.md), [Stage 4 specification and API](Documentation/Stage4.md), [Stage 3 specification and API](Documentation/Stage3.md), [Stage 2 specification and API](Documentation/Stage2.md), [Stage 1 historical specification](Documentation/Stage1.md), and [verification guide](Documentation/Verification.md). Stage 10 will address NGO integration refactoring and Photon removal. Stage 7 has explicit limits on world pickup interaction, physical item transfers, presentation and persistent/networked definitions; see Stage 7 documentation. Stage 6 has explicit limitations for properties needing assets, runtime mutation of preconfigured abilities, and network authority; see the Stage 6 coverage matrix.

## Stage 8

See [Stage 8 API and qualification](Documentation/Stage8.md) for combat, health, attribute and presentation contracts and remaining gaps.

## Stage 9

See [Stage 9 API and qualification](Documentation/Stage9.md). Re-run **Horizen > Setup Sample Game** to generate/register the Stage 9 input and animation assets. Native Unity compilation and runtime qualification remain outstanding.

## Stage 10

See [Stage 10 NGO integration, Lua API and Photon migration](Documentation/Stage10.md). Re-run **Horizen > Setup Sample Game** to create and register the network test prefab. Use the optional networking editor migration commands only after backing up the project. The archive does not itself remove external Photon assets. Unity compilation, native tests, and two-peer qualification remain outstanding.

## Stage 11

See [Stage 11 Unity Multiplayer Services and Lua sessions](Documentation/Stage11.md). The default sample remains offline. The opt-in cloud test requires a linked Unity Cloud project with Authentication, Lobby and Relay configured. No third-party package source is changed.

## Stage 12

See [Stage 12 character replication, server commands and qualification](Documentation/Stage12.md). Prepare an authored native network character prefab with **Horizen > Networking > Prepare Selected Character Replication** and rebuild Addressables on every peer. The default sample remains offline. Server-owned commands and server-written snapshots are implemented; full vendor replication, remote-owned player authority and native late-join reconciliation remain unqualified. No Unity execution or project-wide Photon removal is claimed.

## Stage 13

See [Stage 13 Lua RPC, messages, variables and role lifecycle](Documentation/Stage13.md). Register matching schemas before connecting and await `Network.awaitReady()` on a client. Server-only writes, owner validation, bounded decoding and scope-owned handler tasks are implemented. The default sample remains offline. Use the provided two-process qualification script for transport testing. Stage 14 now introduces the Unity Behavior runtime graph compiler.

## Stage 14

See [Stage 14 native graph compiler and qualification](Documentation/Stage14.md). Use the installed Unity Behavior 1.0.17 package. Lua-defined trees compile to actual native nodes and run through BehaviorGraphAgent. The sample stays offline. Stage 15 will expand the native task catalog with Behavior Designer core task conversions; Stage 16 will cover Movement Pack, UCC and Deathmatch AI tasks.

## Stage 15

See [Stage 15 core task API and qualification](Documentation/Stage15.md) and the [per-task coverage audit](Documentation/Stage15TaskCoverage.md). 466 of 512 source entries have registered mappings; the remaining entries and unqualified behavioral differences are explicitly documented. Stage 16 covers Movement Pack, UCC and Deathmatch AI.

## Stage 16

See [Stage 16 tactical task API](Documentation/Stage16.md) and [source task coverage](Documentation/Stage16TaskCoverage.md). The new adapters run through native Unity Behavior and UCC, without a Behavior Designer runtime dependency. Mapped task names do not imply exact vendor behavioral parity. Stage 17 adds custom Lua behavior nodes and multiplayer AI.

## Stage 17

See [Stage 17 custom Lua nodes and server AI](Documentation/Stage17.md). Server graphs use private native graph hosts, and only explicit publication through existing NGO variables is replicated. Run the offline and opt-in network qualification tests after importing. No vendor packages or manifests are changed. Stage 18 covers UI Toolkit, audio, graphics and remaining engine APIs.

## Stage 18

See [Stage 18 UI Toolkit, audio, graphics and platform APIs](Documentation/Stage18.md). Re-run Setup Sample Game to create/register the sample panel, HUD, audio clip, material and renderer fixture. The graphical HUD is local; server builds can construct detached UI trees without displaying them. No vendor source or project manifest is changed. Stage 19 will add persistence, localization, settings and development tooling.

## Stage 19

See [Stage 19 persistence, localization, settings and diagnostics](Documentation/Stage19.md). Re-run Setup Sample Game to register the English and French Addressable catalogs. Use **Horizen > Development > Validate Project** for read-only compile-only checks. Save slots, storage namespaces and profile records are local, versioned and backed up; the sample uses its own game namespace. Unity execution and platform file replacement still require qualification. Stage 20 covers the complete sample game and final API/standalone audit.

## Priority 1 — Character construction completion pass

See [Priority 1 APIs, scope and remaining gaps](Documentation/Priority1.md). The factory supports explicit and humanoid ragdolls, movement type selection, original construction recipe copying, bounded in-place reconfiguration, expanded native effects and ability properties, and per-character clip overrides. Re-run Setup Sample Game to register the rig fixture. Full UCC editor parity and Unity qualification remain outstanding.

## Priority 2

See [Priority 2 — dynamic items, combat and presentation](Documentation/Priority2.md) for construction recipes, native module configuration, pickup and equipment transfer limitations, and qualification steps. Run **Horizen > Setup Sample Game** again to register the new fixtures.

## Priority 3

See [Priority 3 — multiplayer infrastructure and authority](Documentation/Priority3.md) for synchronized build maps, direct ticket admission, server-owned avatar control, replicated stack loot, variable resynchronization, migration readiness and remaining vendor limitations. Run **Horizen > Setup Sample Game** again. The new two-process qualification module is opt-in; the default sample stays offline.

## Priority 4

See [Priority 4 — remaining Behavior Designer core tasks](Documentation/Priority4.md) and [the current 512-entry coverage audit](Documentation/Priority4TaskCoverage.md). All 45 previously unmapped concrete paths now have explicit native adapters or graph mappings; EntryTask remains the implicit root. Typed field/property/method adapters, game-isolated preferences, deferred graph/entity lifetime operations, Addressable assets, named subgraphs and multi-output vector extraction are included. Mapping coverage is not exact Behavior Designer behavioral parity or Unity qualification.

## Priority 5

See [Priority 5 tactical AI and match management](Documentation/Priority5.md). New native task adapters extend perception, cover, cooperative movement, equipment selection, native reload and resource collection. The game-scoped Deathmatch service tracks authoritative participants, scores, team memory and spawn markers. All original task paths are retained. This is expanded functionality, not full vendor behavioral parity.

## Priority 6

See [Priority 6](Documentation/Priority6.md) for native Addressable graph loading, dynamic subgraphs, native event channels, reactive conditional aborts, portable checkpoints, trusted same-VM native state snapshots and server NPC graph commands. Native authored assets remain offline-only. Native compilation, exact live-state restoration and multiplayer tests are not yet qualified.

## Priority 7

See [Priority 7 gameplay API and qualification](Documentation/Priority7.md) for persistent input profiles, paired local input users, URP camera stacks, native 2D physics, joints, local physics scenes, Playables clip mixers, authored Avatar assignment and Timeline control. Re-run Setup Sample Game and rebuild Addressables. Full native parity and Unity qualification remain outstanding.

### Priority 8 presentation extensions

See [Priority8.md](Documentation/Priority8.md) for the new UI Toolkit controls and templates, DSP playback, filters, private procedural geometry, render targets, compute shaders, optional volume profiles, HDR output and particle configuration. Run Setup Sample Game again to register the new fixtures. Native compilation and runtime qualification remain required.

### Priority 9 persistence and development extensions

See [Priority 9](Documentation/Priority9.md) for opt-in stable-ID world checkpoints, bundled settings/input profiles, writer exclusion, rollback of synchronous presentation settings, CLDR-derived plural categories, localized layout direction, Editor-controlled module reload and cooperative breakpoints. The new **Horizen > Development > Build Standalone Player** command validates content and builds Addressables before invoking the desktop player build. The supplied tests and build command still require Unity qualification. Stage 20 has not commenced.

## Completion pass 2 — Priority 1

See [Completion2Priority1.md](Documentation/Completion2Priority1.md) for centralized scope and global lifecycle authority, pending child-operation cancellation, shutdown admission, native scene/physics/NGO drain barriers and conservative pool dependency retention. Stage 20 remains outstanding.

### Completion pass 2 — Priority 2

[Character construction and recipe extension](Documentation/Completion2Priority2.md) documents portable generated/prefab recipes, selected configuration capture, nondestructive structural rebuilding and controller conversion, native Lua-configured capabilities and Editor recipe export. Full live-state cloning and arbitrary UCC editor parity remain outstanding. Run the included Unity regression tests after rebuilding Addressables.

### Completion pass 2, Priority 5

[Portable item recipes and native combat state](Documentation/Completion2Priority3.md) documents definition import/export, item reconstruction, supported native magazine and attribute state, generated equipment transfers, selected authored magazine transfers and expanded action configuration. Regenerate the sample fixtures and rebuild Addressables before running the new regression tests. Full Item Manager and multiplayer parity remain outstanding.

### Completion pass 2 — Priority 4

[Multiplayer authority and player control](Documentation/Completion2Priority4.md) documents named expiring admission tickets, an optional MPS roster-ticket Lua gate, server-approved gameplay intents, held-action leases, logical possession and local camera/HUD integration. The vendor RPC ingress audit is not a security certification. Full upstream authorization, secure identity issuance and real two-peer qualification remain required.

### Completion pass 2 — Priority 5

See [replicated recipe content](Documentation/Completion2Priority5.md) for server-owned generated characters, generated-item loadouts, visual-only network carriers, late-join descriptions, idle checkpoints and explicit reconnect reservations. Regenerate sample assets and rebuild Addressables. Native Unity qualification remains required.

### Completion pass 2 — Priority 6

See [Completion2Priority6.md](Documentation/Completion2Priority6.md) for server recipe NPC authority, possession-safe AI shutdown, composable reactive guards, selectable native subgraphs, stable-reference behavior checkpoints, replicated match scoreboards and match restoration. The new tests require Unity qualification; authored graphs and arbitrary native graph replacement remain restricted. Stage 20 has not commenced.

### Completion pass 2 — Priority 7

See [Completion2Priority7.md](Documentation/Completion2Priority7.md) for simultaneous managed cameras, explicit local player joins and input construction, network input forwarding, native physics materials/joint drives/articulations, layered Playables state graphs, and optional native runtime Timeline authoring. Unity compilation and native test execution are still required.

### Completion pass 2 — Priority 8

See [world persistence](Documentation/Completion2Priority8.md) for reconstructible stable-ID world archives, optional managed scene reconstruction, portable Lua component state, native character/loadout restoration, root body snapshots, compiled behavior checkpoints, sequential save migrations and server-private recipe roster recovery. `WorldState` remains the original transform-only checkpoint API. The new scope-based archive API is deliberately bounded; it does not serialize arbitrary Unity objects or migrate native network ownership. Unity runtime qualification remains outstanding.

## Completion pass 2 — Priority 9

See [Completion2Priority9.md](Documentation/Completion2Priority9.md) for native TreeView collections, explicit data refresh, detailed UI input events, logical audio buses, runtime textures and render-target consumers, mesh vertex updates, asynchronous GPU readback, lighting and advanced particle modules, imported-module source watching, cooperative stack/symbol inspection, and LuaLS library export. These are bounded capabilities; full vendor and rendering parity and Unity execution remain unqualified. The next pass is Priority 10 (project-wide migration and deployment), before Stage 20.

### Completion pass 2 — Priority 10

See [Completion2Priority10.md](Documentation/Completion2Priority10.md) for the expanded NGO-only dependency audit and build gate, exact-source optional GreedyVox hardening, restricted recipe-direct network policy, normalized legacy behavior conversion, Dedicated Server builds, launch options, and the two-process qualification harness. Existing MPS rooms remain available in the default policy. External vendor packages and project settings must be migrated in the actual project; native compilation and target qualification remain outstanding. Stage 20 has not commenced.

### Completion pass 3 — Priority 1

See [authority and lifecycle closure](Documentation/Completion3Priority1.md) for scoped mutation guards, server recipe simulation boundaries, explicit server endpoint gameplay permissions, delayed candidate publication, atomic deferred event batches, exclusive Addressable instance ownership and generated-item teardown. Native Unity qualification and full vendor pool cleanup remain outstanding.

### Completion pass 3 — Priority 2

See [live native character authoring](Documentation/Completion3Priority2.md) for current-state recipe export, native configuration inspection, idle live snapshots and reconstruction, state-preserving structural/controller replacement, in-place AI/Lua role handoff, declarative custom ability conditions, movement transforms and validated JSON template import/export. The prior construction-only APIs remain available. Unity compilation and native qualification remain required.

### Completion pass 3 — Priority 3

See [Completion3Priority3.md](Documentation/Completion3Priority3.md) for explicit physical-item identities, distinct-slot same-definition items, scoped removal and transfer, extended character/world/server recipe snapshots, generated exact-slot equipment rule persistence, detached gameplay attachment authoring, typed module patches and native magic/verified grenade configuration. Unity native qualification remains required.

### Completion pass 3 — Priority 4

See [Completion3Priority4.md](Documentation/Completion3Priority4.md) for visual-only remote recipe models/equipment, sampled animation and ragdoll poses, dynamic authoritative inventory commands and late-join qualification. Rebuild both peers (NGO protocol 24), regenerate sample fixtures and rebuild Addressables. Native Unity qualification is required.

### Completion pass 3 — Priority 5

See [Multiplayer security and responsiveness](Documentation/Completion3Priority5.md) for externally signed single-use admission, sequenced input, bounded cosmetic prediction and reconciliation, historical targeting queries and named-avatar reconnect retention. The NGO protocol is 25; rebuild both players and Addressables. The opt-in strict-policy qualification harness includes replay rejection and reconnect checks. Native Unity and production security qualification remain outstanding.

### Third completion pass — Priority 6

See [Completion3Priority6.md](Documentation/Completion3Priority6.md) for reactive predicates, deferred topology replacement, tactical tasks and legacy JSON extraction.

### Third completion pass — Priority 7

See [Completion3Priority7.md](Documentation/Completion3Priority7.md) for independent local UCC camera possession, runtime input schemes and device notifications, configurable joint limits, multi-axis articulations, procedural mesh colliders, 1D blend states and Timeline overlap/easing. These are bounded native APIs; Unity compilation and native qualification remain required.

### Completion pass 3 — Priority 8

See [Completion3Priority8.md](Documentation/Completion3Priority8.md) for multi-scene schema-2 world archives, live-character and item state integration, native prefab patches, expanded generated collider/material and joint/articulation restoration, and selected server-variable persistence with stable carrier references. Existing schema-1 reads remain supported. Unity qualification is still required.

### Third completion pass — Priority 9

See [Completion3Priority9.md](Documentation/Completion3Priority9.md) for scoped automatic UI binding, keyed list selection, hierarchical audio buses, private mesh topology replacement, a portable item recipe designer, diagnostic summaries and expanded LuaLS definitions. Rebuild Addressables for the explicit graphical qualification fixture. Native compilation and qualification remain required.

### Third completion pass — Priority 10

See [Completion3Priority10.md](Documentation/Completion3Priority10.md) for the project-wide migration inventory, expanded vendor review ledger (schema 2), immutable signed-only direct deployment, strict release builds and SHA-256 payload integrity/qualification tools. Regenerate the vendor review ledger in the full project; older ledgers no longer pass the gate. Stage 20 remains the playable game implementation. No external vendor files were changed by this archive.
