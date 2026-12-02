# Completion pass 3 — Priority 10: Vendor migration and release deployment

Engine 0.19.30 builds on the supplied 0.19.29 archive. Changes remain under `Assets/Horizen`. Existing GUIDs and the NGO protocol (25) are preserved. Importing this release does not remove, replace or install vendor packages. The full project must be opened to run the Unity migration and build gates. This is the last scheduled completion priority before Stage 20, not a claim of complete engine parity.

## 1. Project-wide migration inventory

Run **Horizen > Deployment > Generate Project Migration Inventory** in the target project after compilation. The command writes `Library/Horizen/ProjectMigrationInventory.json`, with registered legacy-like packages, imported legacy-like assets, transitive incoming dependencies from nonlegacy prefabs/scenes/ScriptableObjects/animation controllers/playables, and player readiness blockers. Unlike the existing player closure check, it also inventories content outside current build roots so dependencies can be reviewed before removing packages. Name patterns are conservative; report candidates are not automatic deletion instructions. The existing `Audit Photon Dependencies`, `Audit Legacy Player Dependencies`, and `Check NGO-only Player Readiness` commands remain available.

The readiness check additionally reports registered Photon/Behavior Designer-like packages, target-compatible legacy-named plugins, unresolved preloaded assets, package Resources content, and legacy serialized type references in controllers/playables. These are static candidates and may include disabled or editor-only code. Migrate and review them in the actual project rather than suppressing the scan. Some names will be false positives; nonstandard GUIDs, binary references, reflection, dynamically downloaded catalogs and third-party build processors may still escape the scan.

Migration workflow:

1. Commit or back up the complete Unity project, including `Packages`, `ProjectSettings`, `Assets`, and `.meta` files.
2. Generate the migration inventory; replace native PUN components using the existing NGO setup workflow. Use `Tools/migrate_legacy_behavior.py --inspect` to inventory legacy JSON trees, then convert supported cases and manually review unsupported behavior semantics with `Behavior.migrateLegacy` and `Behavior.validate`.
3. Remove or relocate legacy asset/package directories only after replacing incoming references; retain the generic UCC multiplayer define and remove the legacy Photon and Behavior Designer multiplayer defines using the explicit selected-target command.
4. Resolve packages and compile for both Player and Server. Re-run the readiness checks. The current archive does not contain the legacy assets or package manifest, so no actual vendor dependency removal has been performed.

## 2. Expanded native ingress review

`Generate Vendor Review Ledger` now emits schema 2. Move the previous schema-1 ledger aside and generate a new ledger at `Library/Horizen/VendorReview.json`; old ledgers deliberately fail the build gate. It includes installed GreedyVox and Opsive package source and non-Horizen project source under Assets (including legacy/editor source candidates), and fingerprints code, assembly definitions, JSON, DLLs and both project package manifest and lock. It reports recognizable RPC, named/unnamed message and approval callback sites. The ledger is target-independent so the same reviewed source can be used in both builds. A reviewer must provide actual authorization notes for every candidate; the tool cannot establish correctness of those notes or prove the absence of unrecognized ingress. Binary DLLs are hashed but not decompiled. The existing exact-source GreedyVox embedding and patch commands are retained unchanged; no additional vendor code has been patched by this archive.

## 3. Immutable signed-only deployment policy

A new optional field extends the existing `recipeDirect` manifest policy:

```json
{
  "networkPolicy": "recipeDirect",
  "requireSignedAdmission": true,
  "exitOnFault": true
}
```

Place this object at `deployment` in `Resources/Horizen/game.json`. Older manifests default to the prior behavior. `requireSignedAdmission` requires `recipeDirect` and rejects unsigned ticket configuration/issuance, cloud admission, local host mode and a dedicated-server startup without a live signed verifier. Disabling the verifier does not disable the immutable policy: a subsequent server start requires fresh issuer configuration. The client must supply a signed-format bearer credential, whose signature is verified on the server before synchronization. `Network.requiresSignedAdmission()` and the entry context's `requireSignedAdmission` expose the setting. The server can configure the existing `Network.Admission.configureSignedFromEnvironment()` path; clients can use `connectFromEnvironment()` or the ordinary ticket option.

This is a strict direct deployment gate, not UGS authentication or an encrypted game transport. The external issuer must authenticate and authorize users independently; use protected credential delivery and game networking. Keep issuer secrets out of Lua source, command-line arguments, logs and build artifacts. The default sample manifest remains a development manifest; no existing sample is forced into release mode.

## 4. Release build provenance

Use the existing `Horizen.Editor.StandaloneBuild.BuildFromCommandLine` with `-horizenRelease` and a new/empty dedicated output directory outside the project. This option implies NGO-only gating, rejects development builds and macOS, requires `recipeDirect`, signed admission and `exitOnFault`, and keeps the existing selected-target checks, vendor review, project content validation, Addressables build, and explicit scene list. Use the matching `-standaloneBuildSubtarget Server` or `Player`, and pass `-horizenServer` only for Server. The shared client/server manifest must not require headless execution for the Player. Use the actual installed Unity executable (6000.6.11f1 is the earlier repository baseline).

Example (adjust platform, executable, paths):

```sh
Unity -batchmode -quit -projectPath /project -buildTarget Linux64 \
  -standaloneBuildSubtarget Server \
  -executeMethod Horizen.Editor.StandaloneBuild.BuildFromCommandLine \
  -horizenServer -horizenRelease -horizenBuildOutput /releases/server/HorizenServer.x86_64
```

Build a graphical client separately with `-standaloneBuildSubtarget Player` and an independent output directory. Successful builds write `<player>.horizen-build.json` with engine/game/Unity versions, explicit target and subtarget, scripting backend, scene roster, protocol, entry address, manifest policy, manifest SHA-256, package-lock SHA-256, reviewed vendor digest, full project-input fingerprint and shared Assets/Packages fingerprint. The project input hash includes Assets, Packages and ProjectSettings after the Addressables build, and is checked again after player build along with the vendor review. If inputs change the command rejects the output and does not write a successful receipt. Symlink/reparse-point source and output paths are rejected in strict mode. This captures local source inputs, not all cached packages, SDK/compiler binaries or remote bundles; the package lock and selected vendor review supplement it. No reproducible-build claim is made.

## 5. Release integrity and compatibility

`Tools/release_bundle.py` uses standard-library Python only. On each completed isolated build directory:

```sh
python Assets/Horizen/Tools/release_bundle.py seal /releases/server HorizenServer.x86_64
python Assets/Horizen/Tools/release_bundle.py verify /releases/server --expected-digest <trusted-manifest-sha256>
python Assets/Horizen/Tools/release_bundle.py pair /releases/server/HorizenServer.x86_64 /releases/client/Horizen.x86_64
```

Seal records a bounded deterministic list of regular payload files, sizes and SHA-256 digests plus the strict build receipt in `horizen-release.json`; it refuses overwriting existing manifests, symlinks, hardlinks, reparse points, case collisions and incompatible receipts. Verify independently enumerates files (never follows recorded manifest paths), rejecting missing, changed or unexpected files. Pair checks Server/Player roles, game/engine/Unity versions, protocol, entry point, shared content, exact manifest, package lock and reviewed vendor digest. Target-specific project-input digests may differ. Pair does not prove that platform-specific Addressables catalogs are complete or semantically identical. Use an independently trusted copy of the manifest hash; a locally rewritten unsigned manifest can otherwise conceal modified files. This is integrity checking, not signing, malware scanning or proof of Unity execution. Run on trusted, quiescent files, not a directory concurrently written by another process. Keep logs and user-generated data outside the sealed tree.

## 6. Qualified release fixture

For the existing loopback signed-reconnect test, set `scripts.entryPoint` to `scripts/network_priority25_qualification`, set the strict deployment flags above and use a sufficient startup timeout. Run Setup Sample Game, rebuild Addressables and both players with `-horizenRelease`, then seal them. Run:

```sh
python Assets/Horizen/Tools/qualify_players.py \
  --server /releases/server/HorizenServer.x86_64 \
  --client /releases/client/Horizen.x86_64 \
  --logs /qualification/run01 --signed-reconnect --verify-release --port 18825
```

The launcher verifies both sealed inventories and their compatibility before starting processes, and re-verifies after successful fixture markers and process exit codes. `--graphical-client` omits the headless flags for the clients when a display is available. Successful verified runs write `qualification.json` in the external log directory with both release-manifest digests, entry point, protocol and result. The updated fixture also checks rejection of legacy admission configuration when the immutable flag is enabled. This qualification is for the exact fixture builds, not the shipping game: restore the real entry point and build, seal and qualify that game separately. Do not deploy the test issuer or test game as production. The default launcher remains backward-compatible with older unsealed fixture builds.

## Verification and boundaries

Two new Unity EditMode tests cover manifest compatibility and signed-only policy validation. Six new Python tests cover seal/verify, unexpected/missing/modified files, compatibility, invalid receipts, links/collisions and hostile inventory paths. Existing Python tests retain mock process and migration checks. Unity compilation, Test Runner, actual vendor migration, vendor patch application, native security review, Addressables/player builds and native multiprocess qualification require the full project and are not performed here. Production issuer and transport, independent UGS token verification, MPS dedicated allocation, complete Behavior Designer conversion, native physics/combat rollback and remaining prior-priority gaps remain outstanding. Stage 20 is the next scheduled implementation: a complete playable sample game, rather than another claim of finished vendor parity.
