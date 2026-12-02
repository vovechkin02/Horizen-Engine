# Verification guide — Stage 6

Run **Horizen > Setup Sample Game** after extracting the archive. Select the generated bootstrap scene and use the Addressables Asset Database Play Mode script or build Addressables content. The Stage 4 sample loads a module, instantiates an Addressable entity, adds a trigger collider, attaches a rotating script, emits a scoped event and destroys the entity. Check the logs for component start, event and destroy notifications.

Run the existing EditMode and PlayMode tests in Unity Test Runner. StageThreeRuntimeTests covers hierarchy, transforms, forged/stale handles, native component properties and aliases, independent script lifecycle, event delivery and cancellation, lease transfer, asynchronous module load and illegal callback yielding. EntityPhysicsTests covers actual 3D trigger callbacks and Addressable entity destruction. The existing Stage 1/2 tests are retained.

For CI, use the installed Unity Editor batchmode with `-runTests -testPlatform EditMode` and `-runTests -testPlatform PlayMode`, separate XML results and log files. Run sample setup before PlayMode. Build Addressables and the standalone player, then qualify the same sample with IL2CPP where applicable. Verify that the bootstrap scene is the first enabled scene in the active Build Profile.

Local qualification: Lua syntax parsed with Lua 5.3 (not MoonSharp), JSON/assembly definitions parsed, C# delimiter scan, ZIP integrity and preservation of existing Unity metadata. Unity Editor and C# compiler are not available in the delivery environment, so compile, real MoonSharp tests and standalone/IL2CPP behavior are unverified. Do not treat local structural checks as Unity execution.

StageFourRuntimeTests covers state/mode lifecycle, pause/resume, event dispatch, failure recovery, cancellation and scene handle validation. SceneLifecycleTests exercises actual scene loading, activation, transition, scene entity ownership and unload. The generated sample scenes must be registered by setup. The new tests are provided but have not been executed in Unity.

StageFiveRuntimeTests adds definition validation, template copying, missing model rollback, cancellation and rejection of invalid character prefabs/entities. CharacterConstructionTests uses the real UCC builder and Addressable sample prefab to exercise character creation, identity, teleportation, activation and scene/resource lifetime. The Stage 5 sample uses the existing registered empty visual prefab as a deliberately minimal NPC; supply actual models/controllers to create a visible animated character. Run the full EditMode and PlayMode suites and inspect native UCC errors. In addition, qualify player input, inventory setup, animator/arms, state presets, multiple models and standalone IL2CPP on actual game assets. The delivered tests have not run in Unity.

StageSixRuntimeTests exercises the installed native type catalog, case-insensitive aliases, rejection of arbitrary CLR types, and discoverable property descriptors. CharacterControlTests exercises real native UCC movement-type switching, ability start/stop and removal, effect start/stop and removal, stale/foreign handles, force, and event delivery. Run with the sample registered. Verify actual locomotion on a baked NavMesh and real animated character assets; this archive has not been compiled or executed in Unity. Test multi-effect self-expiration separately because the native UCC revision has active-effect indexing issues. Verify the optional Agility and Climbing add-ons on geometry matching their requirements.

## Stage 7 qualification

Re-run **Horizen > Setup Sample Game** to generate native sample inventory assets before entering Play Mode or running `InventoryLifecycleTests`. Run `StageSevenRuntimeTests` in EditMode and the complete existing regression suite. Confirm native capacity, equipment animation completion, generated rule validity, drop/pickup lifetime and scope teardown in actual Unity. Build Addressables and a standalone IL2CPP player for final qualification.

## Stage 8 qualification

Unity compilation, EditMode/PlayMode execution, native hitscan firing, model/IK and IL2CPP player tests remain unverified in the packaging environment. See Stage8.md for the test and manual qualification contract. The generated archive is restricted to Assets/Horizen; existing metadata is retained.

## Stage 9

Re-run **Horizen > Setup Sample Game** to generate/register input and animation assets. Run `StageNineRuntimeTests` in EditMode and `StageNineGameplayTests` in PlayMode with the existing suites. Qualify native camera attachment, player switching, physical-device input and cancellation, real Animator state transitions, Addressables, scene ownership and standalone IL2CPP. Unity is unavailable in the delivery environment.

## Stage 10

Re-run **Horizen > Setup Sample Game** and run `StageTenRuntimeTests` and `StageTenNetworkTests` along with all previous tests. The native host test uses UDP port 18777 on localhost. Run the Photon migration audit and follow `Stage10.md` before claiming project-wide Photon removal. Test host/client and dedicated-server/client on separate Unity processes, then qualify UCC native character replication and standalone IL2CPP. No Unity execution was performed in the archive environment.

## Stage 11 qualification

Install `com.unity.services.multiplayer` 1.1.2 and verify dependency resolution, then run all EditMode and ordinary PlayMode tests (including StageTenNetworkTests). Run the explicit StageElevenCloudTests only on a configured test project with live service access and authorization to create a private Relay session. See Stage11.md for two-client, disconnect, cancellation, matchmaking and IL2CPP qualification. The delivered archive was structurally checked but not compiled or tested in Unity.

## Stage 12 qualification

Run **Horizen > Setup Sample Game**, the new `StageTwelveRuntimeTests`, updated `StageTenNetworkTests`, and all previous tests. Configure an authored UCC/GreedyVox NPC prefab and use the explicit `StageTwelveCharacterTests` and optional two-process qualification Lua module described in Stage12.md. Confirm server/observer and owner-only state permissions, native movement/equipment/combat and health/respawn separately from read-only snapshots. Unity, multi-peer and IL2CPP execution have not been performed. Vendor RPC authorization must be hardened and independently qualified before public deployment.

## Stage 13 qualification

Run `StageThirteenRuntimeTests` and `StageThirteenNetworkTests`, then the two-process `network_stage13_qualification` script documented in Stage13.md. Test both direct and Relay connections, dedicated server roles, hidden-object and private-variable visibility, request timeout/disconnect, schema mismatches and malicious-client rejection. No Unity execution or IL2CPP qualification was performed in the delivery environment.

## Stage 14 qualification

Use Unity Behavior 1.0.17. Run `StageFourteenRuntimeTests` and `StageFourteenBehaviorTests` with all earlier tests. Re-run Setup Sample Game and check the native behavior graph sample completes. The PlayMode test inspects actual BehaviorGraphAgent components and their independent graphs and native blackboards; it also covers linked assignments, condition evaluation, finite repeats, lifecycle, change events and scope cleanup. Confirm Unity compilation and run a standalone IL2CPP build with managed stripping enabled. No Unity execution is claimed in this delivery.

## Stage 15 qualification

Run StageFifteenRuntimeTests and StageFifteenBehaviorTests alongside all prior suites. Check typed catalog initialization, native graph cloning and blackboard links, scored traversal, fail-fast parallel execution, guard cleanup and buffered signal delivery. Exercise each component adapter with compatible scene assets. Re-run Setup Sample Game and verify Stage 15 completion. Test IL2CPP separately. See Stage15TaskCoverage.md for the outstanding source entries; registration alone does not establish behavioral equivalence.

## Stage 16 qualification

Run `StageSixteenRuntimeTests` and `StageSixteenBehaviorTests` after importing the archive and setting up the sample. Qualify actual baked NavMesh movement and cancellation, native UCC locomotion and abilities, perception occlusion, item/weapon modules, cover reservation, team signals and IL2CPP in the Unity project. The archive was structurally checked; Unity execution was not available. See Stage16.md and Stage16TaskCoverage.md.

## Stage 17 qualification

Run StageSeventeenRuntimeTests and StageSeventeenBehaviorTests with all previous suites. The server NPC test is explicit and requires the Stage 12 network fixture. Re-run Setup Sample Game and check the Stage 17 completion log. Run the separate two-process module described in Stage17.md to test a remote client and explicit publication. Verify cancellation, stop, session loss, deactivation, actual NavMesh motion, combat and IL2CPP independently. Unity execution was not available during packaging.

## Stage 18 qualification

Run `StageEighteenRuntimeTests` and `StageEighteenPresentationTests` with all previous tests. Re-run Setup Sample Game, build Addressables, verify the HUD and preview sound, validate authored mixer parameters and renderer fixture in Play Mode, and qualify a graphical standalone IL2CPP player. The delivery environment has no Unity Editor or C# compiler; archive, metadata, source structure and Lua syntax checks do not establish native compilation or execution.

## Stage 19 qualification

Run StageNineteenRuntimeTests and StageNineteenLocalizationTests alongside all earlier suites. Re-run Setup Sample Game and use Horizen > Development > Validate Project. Check persistence across application launches, corrupt-record recovery, schema migration, locale fallback and HUD updates, native presentation settings restoration and diagnostics. Exercise File.Replace on each standalone target; verify full disk and permission failures, and build IL2CPP separately. No Unity or native filesystem execution of the C# implementation was performed during delivery.

## Priority 1 qualification

Run PriorityOneRuntimeTests and PriorityOneCharacterTests after Setup Sample Game; see Priority1.md for native ragdoll death/respawn, camera, audio, animation and IL2CPP checks. The delivered source and archive were statically validated; no Unity execution occurred.

## Priority 2 qualification

Run Setup Sample Game again, then PriorityTwoRuntimeTests and PriorityTwoInventoryTests along with all earlier tests. Test each generated native action with valid UCC input, animation, look source, item ability and perspective configuration; confirm pickup/drop behavior and asset retention after source-character teardown. No Unity compilation or player execution was performed in the delivery environment. See Priority2.md for gaps.

## Priority 3 qualification

Run PriorityThreeRuntimeTests and PriorityThreeNetworkTests after sample setup; run the network_priority3_qualification module in two standalone players. Verify single-use admission, NGO map completion and timed-out peer handling, late-join stack replication, cache resync, assignment expiry and collection against a real UCC prefab. Run the editor NGO-only player readiness check, review vendor RPCs and qualify standalone IL2CPP. These tests have not been executed here.

## Priority 4 qualification

Run `PriorityFourRuntimeTests` (compile every newly mapped path) and `PriorityFourBehaviorTests` (native graph lifecycle, interruption, typed accessors, object references, persistence, Addressable spawn and material/audio leases). Re-run Setup Sample Game and check the Priority 4 sample log. Run the existing tests, test native Animator.MatchTarget and legacy animation with authored fixtures, and qualify IL2CPP. These tests are included but not executed here.

## Priority 5 qualification

Run `PriorityFiveRuntimeTests` and `PriorityFiveTacticalTests` alongside Stage 16 and all earlier suites. Check `Priority 5 advanced tactics sample completed` in the default sample. Run a baked-level scenario for geometry cover, queue/formation ordering, flocking, inventory selection, reload, throwable previews, physical/replicated loot and native respawn. Verify that ending the owner scope releases all match subscriptions and tactical reservations, and that a client cannot configure or mutate the authoritative match. Unity compilation and execution were not performed in the delivery environment.

## Priority 6 qualification

Run PrioritySixRuntimeTests and PrioritySixBehaviorTests with all previous suites. Re-run Setup Sample Game and rebuild Addressables for native graph/channel fixtures. Explicitly execute the native graph swap, typed event, native state restoration and same-server NPC graph tests after preparing the existing UCC/GreedyVox prefab. Verify per-agent isolation, binding compatibility, source lifetime, session termination, authority revocation and IL2CPP. Portable checkpoint restoration resumes at the root. See Priority6.md for limitations.

## Priority 7

Run PrioritySevenRuntimeTests and PrioritySevenGameplayTests alongside the previous suites. Verify the Priority 7 extended gameplay sample completion log. Qualify real paired devices, URP stack behavior, humanoid Avatars, authored Timeline tracks, scene unload and IL2CPP on the target Unity installation.

## Priority 8

Run PriorityEightRuntimeTests and PriorityEightPresentationTests after Setup Sample Game and rebuilding Addressables. Qualify real UI list recycling, native audio scheduling/filtering, GPU compute and render target cleanup, URP global volume application, HDR output mode completion and native particle configuration on the target player. See Priority8.md for remaining gaps. Unity compilation and execution were not performed in the delivery environment.

## Priority 9 qualification

Run `PriorityNineRuntimeTests` and the existing EditMode and PlayMode suites. Exercise `WorldState` with a recreated stable roster, save/backup restoration, a deliberately incompatible input profile, and a presentation error after a valid earlier mutation. Test two standalone processes sharing a game storage directory and verify writer contention fails cleanly. Use the Runtime Controls Editor window to reload a loaded module and continue a cooperative checkpoint; verify there is no access during network sessions. Test RTL USS and fonts with Arabic and Hebrew. Run the standalone build command with a clean output path for each installed target and launch the player. See `Priority9.md` for the scope and remaining limitations. Unity and native build/test execution were unavailable during packaging.

## Priority 10

Run PriorityTenRuntimeTests and all retained suites. Verify all API descriptors, expired guard cancellation and exact-once release, scoped polling, explicit AI/RPC scope selection and startup event dispatch. Rebuild Addressables and run the cross-system qualification matrix in Priority10.md. Run `python Assets/Horizen/Tools/generate_api_index.py --check` to detect stale literal binding metadata. Compile and run the full Unity project and standalone players before reporting native qualification. Unity and C# compilation are unavailable in this delivery environment.

## Completion pass 2 — Priority 1 (0.19.11)

Run `CompletionTwoPriorityOneTests` and all retained suites. See `Completion2Priority1.md` for the new global lifecycle policy, cancellation and native drain qualification cases. Check repeated VM lifecycle with domain reload disabled, scene/physics drain, native manager reservation and vendor pool asset retention against the actual package set. Source validation is not a Unity build or native runtime test.

## Completion pass 2 — Priority 2

Run `CompletionTwoPriorityTwoTests` and `CompletionTwoPriorityTwoCharacterTests`, including the explicit sample input conversion test, along with the earlier character suites. Verify recipe cancellation after native initialization, independent input assets, custom UCC start/stop events and timing, ordered native additions, prefab export and rollback of failed reconstruction. Qualify native dependencies and IL2CPP in Unity. See `Completion2Priority2.md`; native compilation and runtime qualification have not been run.

## Completion pass 2, Priority 3

Run CompletionTwoPriorityThreeTests and CompletionTwoPriorityThreeInventoryTests after regenerating sample fixtures and Addressables. Qualify actual native firing/reloading, magazine and reserve conservation, rollback on source/target teardown, authored equipment, shield and battery attributes, hitbox sweeps and continuous magic. Unity compilation, native Test Runner and IL2CPP were not available during packaging.

## Completion pass 2, Priority 4

Run `CompletionTwoPriorityFourTests` and `CompletionTwoPriorityFourNetworkTests`, plus all retained networking tests. Use the actual two-peer native avatar fixture and MPS room steps in `Completion2Priority4.md`. Run the new vendor authority ingress inventory before untrusted multiplayer deployment. The supplied synthetic approval tests do not substitute for native transport verification. Unity compilation, test execution, real MPS/NGO multi-peer and IL2CPP qualification were not performed in the delivery environment.

## Completion pass 2 — Priority 5

Run CompletionTwoPriorityFiveTests and CompletionTwoPriorityFiveNetworkTests. Follow Completion2Priority5.md for host/client, late-join, possession, reconnect, private state, cancellation and teardown qualification. Static packaging validation only; Unity compilation and Test Runner were unavailable.

## Completion pass 2, Priority 6

Run CompletionTwoPrioritySixTests and CompletionTwoPrioritySixBehaviorTests together with the existing behavior, tactical match, recipe and network-intent tests. Rebuild the Addressables fixtures, test nested abort and native subtree interruption, stable-reference checkpoint restore into recreated entities, scoreboard replication/late join, recipe NPC possession, death, despawn and synchronized scene changes. See Completion2Priority6.md for supported semantics and restrictions. Unity compilation and native execution were not available during packaging.

## Completion pass 2, Priority 7

Run CompletionTwoPrioritySevenTests and CompletionTwoPrioritySevenGameplayTests after Setup Sample Game and Addressables rebuild. Run the explicit native Timeline test if the optional package is installed. Qualify split-screen rendering, physical device joins, physics callbacks/drive simulation, layered animation pose evaluation and two-peer input forwarding. See Completion2Priority7.md for scope and limitations. Static archive validation does not establish native compilation or runtime success.

## Completion pass 2 — Priority 8 qualification

Run `CompletionTwoPriorityEightTests` and `CompletionTwoPriorityEightWorldTests`, including the explicit tests after rebuilding the sample Addressables. Qualify managed scene reconstruction and rollback, idle native equipped-item set restoration, ordinary body momentum, stable graph references, archive backups and server batch cancellation in actual Unity. Check that new carrier identities never appear in portable save data and private snapshots are not published through public variables. Native tests and Unity compilation are not executed by the packaging verifier. See `Completion2Priority8.md` for the exact supported scope and limitations.

## Completion pass 2 — Priority 9

Run `CompletionTwoPriorityNineTests` and `CompletionTwoPriorityNinePresentationTests`, plus the retained suites. Verify virtualized tree rows in an on-screen UIDocument; source disposal while a material and UI image consume a texture; audio bus fades and source cleanup; async GPU readback cancellation and native buffer lifetime; actual particle curves, bursts, trails, collision, and light configuration on each intended render pipeline. Exercise TextAsset reimport (valid and invalid changes), named/source checkpoints and LuaLS export in an offline Editor VM. Check that multiplayer disables development controls. Regenerate the source index and validate previous manifest compatibility. This archive was statically checked; native compilation and tests were not run.

## Completion pass 2 — Priority 10

Run `CompletionTwoPriorityTenTests` and the explicit `CompletionTwoPriorityTenDeploymentTests` alongside all existing suites. Run `Tools/test_qualify_players.py` for mock process orchestration only. Follow `Completion2Priority10.md` to audit Player and Server dependencies (including Addressables and Resources), prepare the opt-in exact-source vendor patch, record a real vendor review, build actual players and execute `Tools/qualify_players.py` against the loopback qualification entry. Independently test MPS rooms and strict direct named-ticket clients, vendor ingress, graphical rendering, IL2CPP, disconnect/reconnect and deployment. No Unity compilation, external package mutation or actual player qualification was performed during packaging.

## Completion pass 3 — Priority 1

Run `CompletionThreePriorityOneTests`, the extended `CompletionTwoPriorityFiveNetworkTests`, and the earlier lifecycle, authority, world archive, native behavior, input and deployment suites. Verify recipe construction, server command acceptance and denial of direct local mutation, including cached descendant handles. Qualify pending operation cancellation, scene shutdown, repeated VM restart and generated/native pooled item teardown in the target Unity project. See `Completion3Priority1.md`. Packaging checks do not establish native compilation or runtime success.

## Completion pass 3 — Priority 2

Run CompletionThreePriorityTwoTests and CompletionThreePriorityTwoCharacterTests. The explicit generated-inventory/controller replacement fixture requires Setup Sample Game and rebuilt Addressables. Test current-property recipe export, independent native character reconstruction, incompatible roster rollback, custom ability gating and movement transforms, and graph detachment during logical AI/Lua role change. See Completion3Priority2.md for the exact supported state and remaining limitations. Static packaging checks alone do not establish native runtime success.

## Completion pass 3 — Priority 3

Run CompletionThreePriorityThreeTests and CompletionThreePriorityThreeInventoryTests with the retained inventory, live character, world archive and recipe networking tests. Regenerate sample fixtures and rebuild Addressables for the explicit dual-slot and attachment tests. Verify native aggregate quantities, sibling magazines, rollback, generated rules, public redaction and removal of item visuals in Unity. See Completion3Priority3.md for the explicit limitations. Static archive validation does not establish native compilation or runtime success.

## Completion pass 3 — Priority 4

Run `CompletionThreePriorityFourTests` in EditMode. Regenerate Setup Sample Game fixtures and build Addressables, select `scripts/network_priority24_qualification`, rebuild both peers and execute the existing two-process harness. Check graphical rendering, animated pose correction, ragdoll recovery, topology supersession, missing asset fallback, disconnect/despawn and dynamic item construction cancellation in native Unity. See `Completion3Priority4.md`. Static packaging does not qualify native execution.

## Completion pass 3, Priority 5

Run `CompletionThreePriorityFiveTests` and retained Unity tests. Rebuild both players (NGO protocol 25), run Setup Sample Game and rebuild Addressables. Use the strict `recipeDirect` qualification fixture and `Tools/qualify_players.py --signed-reconnect` as documented in `Completion3Priority5.md`. Independently verify credential replay/expiry, reconnect after packet loss and quarantine, denied foreign identity, stale pose fallback and authoritative history with actual native clients. Run the Python issuer and launcher tests with `python -m unittest discover -s Assets/Horizen/Tools -p 'test_*.py'`. Packaging checks and mock process tests are not evidence of Unity compilation or native multiplayer qualification.

## Completion pass 3 — Priority 6

Run CompletionThreePrioritySixTests and CompletionThreePrioritySixBehaviorTests, including the explicit NGO host fixture after Setup Sample Game and Addressables rebuild. Run the Python tests from Tools. Qualify native firing/reload and navigation stall handling on actual UCC characters. See Completion3Priority6.md for remaining semantic restrictions.

## Completion pass 3, Priority 7

Run `CompletionThreePrioritySevenTests` and the added explicit tests in `CompletionTwoPrioritySevenGameplayTests` after Setup Sample Game and Addressables rebuild. Qualify two independent UCC cameras and actual physical device loss/recovery, native joint and mesh cooking, nested animation blending and optional Timeline overlap/easing. See `Completion3Priority7.md` for unsupported cases. Static packaging checks do not establish native compilation or runtime success.

## Completion pass 3 — Priority 8

Run `CompletionThreePriorityEightTests` and `CompletionThreePriorityEightWorldTests`, including the explicit server fixture after Setup Sample Game and Addressables rebuilding. Qualify loaded/Addressable multi-scene reconstruction and rollback, native prefab path validation, supported joint drives and articulation coordinates, and stable networkObject variable recovery under fresh carrier IDs. Packaging verifies static source and metadata; it does not execute the Unity runtime.

## Completion pass 3 — Priority 9

Run `CompletionThreePriorityNineTests` and the added explicit native presentation test in `CompletionTwoPriorityNinePresentationTests`. Regenerate sample Addressables for the graphical test. Validate the Item Recipe Designer's exported Lua data against an actual compatible inventory and inspect exported diagnostic JSON and LuaLS. See `Completion3Priority9.md` for bounds and remaining limitations. Static packaging validation does not establish native compilation or execution.

## Completion pass 3, Priority 10

Run `CompletionThreePriorityTenTests` and retained Unity suites. Open the full Unity project, generate the migration inventory, migrate serialized dependencies, resolve packages, and complete schema-2 vendor review. Build matching Server/Player release fixtures, seal and verify with `Tools/release_bundle.py`, then use `Tools/qualify_players.py --signed-reconnect --verify-release`. Use `--graphical-client` for additional rendering qualification on a display. Run all Python tests from Tools. The output archive has no vendor assets or package manifests; a successful local integrity inventory is not native build or security certification. See `Completion3Priority10.md`.
