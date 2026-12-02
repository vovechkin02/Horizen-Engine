# Completion pass 2 — Priority 10: Vendor migration and deployment

Engine **0.19.20**, based on the supplied 0.19.19 archive. All delivered changes are under `Assets/Horizen`; installed vendor code, package manifests, project settings, existing GUIDs and native prefab layouts are not modified by importing this archive. Previous manifests remain accepted. This is the final scheduled completion pass before Stage 20, not a declaration of complete vendor parity or successful native qualification.

## 1. NGO-only player migration gate

Existing `Horizen > Networking > Audit Photon Dependencies` and `Check NGO-only Player Readiness` are retained. The latter now incorporates a broader dependency audit. The selected **Player** or **Server** target's scripting symbols are used; the generic `ULTIMATE_CHARACTER_CONTROLLER_MULTIPLAYER` symbol remains required. The explicit `Set NGO-only Symbols for Selected Target` command remains confirmation-gated and does not delete vendor files.

`Horizen > Deployment > Audit Legacy Player Dependencies` writes `Library/Horizen/LegacyPlayerDependencies.txt`. The audit checks compiled player assembly names and references (including precompiled references), available player source, enabled default build scenes, explicit Addressable entries and folder entries, Resources assets and preloaded assets. It follows transitive serialized dependencies. Text-serialized YAML is inspected for unresolved standard MonoScript GUIDs and legacy Photon/Behavior Designer type names. Package virtual paths are resolved to installed source where possible. Findings are conservative: a source candidate may be inside an inactive preprocessor branch, and a legacy-like name may be a false positive. Binary assets, dynamically delivered catalogs, reflection, custom build processors and missing references outside the inspected closure need separate review. An empty report does not certify that every native dependency has been removed.

Migration order:

1. Commit/back up the project. Keep the installed reference packages while replacing serialized dependencies.
2. Run the dependency audit, replace authored PUN components with the existing native NGO setup tools, and convert legacy AI assets to native Unity Behavior graphs using the task catalog and the converter below.
3. Review all dependent scenes, Resources and Addressables; remove or move legacy package/asset directories only after the dependent references are migrated. The generic UCC multiplayer capability must remain enabled. Remove obsolete dependencies in the actual Unity project as appropriate.
4. Set symbols separately for the selected Player and Server targets, resolve packages, and allow Unity to recompile. Re-run readiness for each target.
5. Complete vendor security review and build qualification. Do not treat the static gate as runtime or security certification.

The connected repository's inspected `Packages/manifest.json` references GreedyVox as a Git package. It does not include embedded package source in this delivered archive. External dependency removal therefore requires the actual Unity project and cannot be completed by replacing only `Assets/Horizen`. MPS/NGO remains the default networking backend; no PUN runtime integration is added.

## 2. Exact-source vendor hardening

The new command **Horizen > Networking > Prepare Hardened Embedded NGO Integration** extends the existing package-embedding workflow. It is explicit and confirmation-gated; it refuses an already embedded package rather than overwriting it. It verifies GreedyVox version 1.0.3 and the exact upstream Git blob identities for both affected files, then patches a private staging copy, applies the existing disconnect-lifecycle correction and publishes the embedded package only after all anchors match. The package cache remains untouched. If Git line-ending conversion or another revision changes the bytes, the command refuses the patch; inspect the source manually rather than weakening the check. Reopen Unity, resolve the embedded package and recompile after applying it.

Inspected upstream: https://github.com/GreedyVox/com.greedyvox.ucc3u6ngo

| File relative to installed package | Inspected Git blob | Change |
|---|---|---|
| `Runtime/Scripts/Character/NetCodeCharacter.cs` | `06b745f4f620921566f5b21527eb7601a809eda3` | `PushRigidbodyRpc` receives native RPC sender metadata and rejects any non-server origin. |
| `Runtime/Scripts/Character/NetCodeLookSource.cs` | `30d0672097260924a0ea348cd93ba063e3ce51ec` | Named-message callback accepts only server-origin updates on spawned clients, rejecting all client-to-server native look traffic. Bounds message length before deserialization. |
| `Runtime/Scripts/NetCodeManager.cs` | Existing exact disconnect block check | Replaces the client's automatic application quit on disconnection with normal lifecycle logging. |

The hardened variant deliberately disables client-owned native UCC force/look input paths. Use server-owned characters and Horizen's logical possession/intent API instead. It does not implement client prediction, lag compensation, owner-authoritative UCC, full vendor RPC sender validation, or secure credential transport. Other vendor ingress remains unreviewed, including additional synchronization and combat paths. Do not deploy native authored multiplayer content to untrusted clients merely because these two changes have been applied. The unpatched package is still required as a reference dependency by existing assembly definitions.

For the selected installed package, **Horizen > Deployment > Generate Vendor Review Ledger** creates `Library/Horizen/VendorReview.json` without overwriting an existing review. The ledger fingerprints package source, assembly definitions, JSON and DLLs, plus project manifest and lockfile, using SHA-256. The inventory is broader than the older server-only audit: RPC attributes, named and unnamed messages, approval callback registrations and additional RPC candidates. Review the actual code behind every entry; record a reviewer, set `reviewed: true` and supply nonempty authorization/validation notes for every exact candidate. The strict build command rejects absent, incomplete, stale or mismatched ledgers. Any changed fingerprint requires a fresh review. This is human review evidence, not a cryptographic signature, automated security proof or complete inventory of every third-party ingress. The fingerprint covers the installed GreedyVox package and dependency lock, not every game or transitive package source file.

## 3. Optional restricted recipe-direct networking

The manifest can opt in to a fail-closed **recipeDirect** profile, distinct from the default `development` profile:

```json
"deployment": {
  "networkPolicy": "recipeDirect",
  "exitOnFault": true,
  "requireHeadless": false
}
```

`Network.getDeploymentPolicy()` and the Lua entry context's `networkPolicy` expose the policy. It is selected before API registration and cannot be changed by Lua. In recipeDirect:

- The native manager must be constructed and owned by Horizen, with matching network prefab hashes enforced. Existing external managers, in-scene NetworkObjects and vendor manager components are refused at startup.
- Registered network prefab assets must pass the existing visual-only `NetworkRecipeProxy` allowlist, with one root NetworkObject and one carrier behavior. Native UCC network prefabs and native loot prefabs are not admitted by this profile. The native simulation exists only on the server. No automatic PlayerObject or synchronized native scene management is allowed.
- Configure named-only tickets before direct host/server startup, using `Network.Admission.configure({tickets={},maxClients=...})`. Raw shared/unnamed tickets are rejected. Clients must supply a ticket. The server consumes named tickets in native approval before synchronizing network objects; expiry, one-use and duplicate-identity checks remain active. A peer that does not complete the Lua protocol within 20 seconds is dropped from the admitted roster; late native connections without an admitted identity are disconnected. Client-connected publication waits for readiness.
- MPS connection/session creation and reconnection are refused in this restricted profile because the existing MPS gate verifies room tickets only after native synchronization. The default profile retains all current Unity Multiplayer Services room, Relay and matchmaking functionality. UGS initialization and authentication APIs are not themselves transport admission.

Example direct server:

```lua
local launch = Deployment.getLaunchOptions()
Network.Admission.configure({tickets={},maxClients=16})
await(Network.registerPrefab("recipe","network/prefabs/recipe-carrier"))
await(Network.startServer({port=launch.port,listenAddress=launch.listenAddress}))
await(Network.awaitReady())
-- A trusted game-side identity issuer must verify the identity and deliver this credential securely.
local ticket = Network.Admission.issue("verified-player-id",60)
```

The server must supply a separate authenticated identity issuer and protected ticket-delivery channel. The direct connection uses the existing UnityTransport configuration; do not expose bearer tickets over an unprotected internet connection. The policy limits Horizen-managed native ingress; it is not a hardened sandbox for arbitrary game code, native scripts or assets. External native object creation and third-party code are still trusted. MPS pre-synchronization verified UGS admission, dedicated MPS allocation integration, fully reviewed vendor authorization, transport protection and production abuse mitigation remain outstanding.

## 4. Native legacy behavior migration

`Behavior.migrateLegacy(export[,aliases])` converts a **normalized data-only export**, rather than interpreting raw Behavior Designer binary or Unity YAML. Each exported node has `task` (existing task catalog path or explicitly mapped source type), optional `id`, `fields` (native field values), and one of `children`, `child` or `root` where the target schema accepts it. Blackboard declarations use the existing native compiler format. Leaf `fields` can contain `args`, `output`, `outputs` and `valueType` as required by the actual adapter. Full class names must have a reviewed explicit mapping when they are not existing catalog paths. No reflection over unknown legacy task methods is used. Unsupported fields and unknown types fail rather than falling back to an idle node.

```lua
local report = Behavior.migrateLegacy({
    schema=1,
    blackboard={ready={type="boolean",value=false}},
    root={task="Composites/Selector",abort="both",guards={{var="ready"},true},children={
        {task="Actions/Wait",fields={seconds=0.25}},
        {task="Game.LegacyIdle"}
    }}
},{["Game.LegacyIdle"]="Actions/Idle"})
local graph = Behavior.compile(report.definition)
```

Aliases resolve to the native compiler's canonical task names. Abort modes other than `none` must be accompanied by explicitly exported per-branch pure guards on a selector; they are converted to the native `reactiveSelector`. No arbitrary legacy condition/action is speculatively evaluated. The converter preserves node IDs and blackboard links, supplies deterministic path IDs for missing IDs, bounds the graph by the existing compiler/portable codec limits, compiles the result for validation and destroys the temporary native graph. It returns the detached `definition`, `mappedTasks`, `mappedNodes` keyed by source node path, `nodeCount`, `warnings` and `requiresRuntimeQualification=true`. The source export is unchanged. Compile and attach the returned definition using the existing Behavior APIs. Export or author normalized fields from the actual legacy task source; do not infer missing serialized shared variables, custom task configuration or legacy abort behavior from class names alone. Raw Behavior Designer asset deserialization, automatic extraction of arbitrary custom fields, exact nested observer equivalence and behavioral qualification remain separate work.

## 5. Dedicated-server builds and launch configuration

`Horizen > Deployment > Build NGO-only Dedicated Server` and the existing `StandaloneBuild.BuildFromCommandLine` support Windows/Linux 64-bit Dedicated Server. Set the matching Unity Standalone **Server** subtarget and install its build module first. The build uses that subtarget explicitly, selected-target compilation, project validation, Addressables build, and enabled default scene list (not an implicit custom Build Profile scene override). All strict builds require the dependency gate and the current vendor review ledger. Output must be new and outside project source/cache directories. Successful builds write `<player>.horizen-build.json` with game and engine versions, Unity version, target/subtarget, scene roster, review fingerprint, build size and completion time. No private admission data is written. Ordinary standalone builds remain available; add `-horizenNgoOnly` to gate the graphical Player build too. Build reports record provenance, not deterministic binary equivalence.

Example command (adapt paths to your installed Unity Editor and project):

```sh
Unity -batchmode -quit -projectPath /path/to/project \
  -buildTarget Linux64 -standaloneBuildSubtarget Server \
  -executeMethod Horizen.Editor.StandaloneBuild.BuildFromCommandLine \
  -horizenServer -horizenBuildOutput /path/to/new/server/HorizenServer.x86_64 \
  -logFile /path/to/server-build.log
```

`Deployment.getLaunchOptions()` exposes only role (`game`, `server`, `host`, `client`), UDP port, numeric address and numeric listen address. Pass `-horizenRole server -horizenPort 7777 -horizenListenAddress 127.0.0.1` to select values. Defaults are game, port 7777 and loopback addresses; duplicate/missing/invalid options are rejected. The game explicitly reads the table and decides which session API to call. The engine does not implicitly start a server or change the entry script. No raw command line, ticket, environment variable or arbitrary file access is exposed to Lua. For a dedicated-only game manifest set `requireHeadless: true`; set `exitOnFault: true` to return a nonzero exit code for fatal startup or game runtime errors even in a graphical player. Headless standalone players also exit nonzero on fault by default. Unity Editor Play Mode never quits the Editor via this fault-exit path.

## 6. Two-process qualification fixture

Run `Horizen > Setup Sample Game` first while the original sample manifest is unchanged. It now registers `scripts/network_priority10_qualification` and the existing recipe carrier. For a disposable qualification build, change the manifest entry point to `scripts/network_priority10_qualification`, leave `networkPolicy` at `development`, set `exitOnFault` to true, and rebuild Addressables and players. The fixture is **loopback-only**, starts an actual dedicated server and client using explicit roles, and must not be shipped as a production game or credential issuer. Use a Server build for the server and a compatible Player build for the client. Build both from the same sources/content and verify their platform-specific Addressables. The fixture tests carrier late-join state, public/private network variable visibility, rejection of server-only RPC and native simulation access from the client, valid RPC round trip, disconnect, recipe despawn and shutdown. It does not use public tickets or test independent UGS verification.

```sh
python Assets/Horizen/Tools/qualify_players.py \
  --server /path/to/server/HorizenServer.x86_64 \
  --client /path/to/client/Horizen.x86_64 \
  --logs /path/to/new/qualification-logs --port 18820
```

The harness launches the executables without a shell, waits for the server-ready marker, then the exact client and server pass markers and successful process exit codes. It bounds the run, retains logs and terminates incomplete children; no Unity run is simulated. `Tools/test_qualify_players.py` exercises orchestration against mock executables, not Unity. Restore the normal game entry after qualification. The fixture does not cover direct named-ticket two-peer exchange, actual physical client rendering, vendor RPC penetration testing, MPS rooms, production dedicated hosting allocation, or IL2CPP stripping. Run these separately.

## Verification and stage boundary

Four additional Unity tests cover manifest defaults, launch parsing, headless rejection, normalized legacy graph validation, unsupported input rejection and an explicit recipe-direct server scenario. Two process-launcher unit tests use mocks and can run with Python. Run Unity compilation, all existing EditMode/PlayMode suites, the explicit new scenario, the native two-process qualification fixture, an independent authorization/security review and actual target builds before calling this release qualified. The packaging environment has no Unity Editor, so no native tests, vendor patch application, vendor package compilation or actual standalone builds are represented as passed.

Stage 20 remains the complete playable sample game. The existing game/qualification scripts are demonstrations, not a full game. Unresolved cross-system gaps from the other priorities (full native client presentation, complete vendor parity, native ownership prediction, arbitrary graph authoring, full world state, voice chat and cloud persistence) are not resolved by deployment tooling.
