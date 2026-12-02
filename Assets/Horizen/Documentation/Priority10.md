# Priority 10 — Cross-system integration and Lua API audit

Engine version: **0.19.10**. This is the final scheduled completion pass before Stage 20, not a claim of full parity with every Unity or Opsive API. The supplied Priority 9 archive is the baseline. No external assets, third-party packages, assembly references or package manifests were changed. Prior manifests through 0.19.9 remain accepted. All previous source files and metadata are retained.

## Implemented integration corrections

| Area | Finding in 0.19.9 | Change in 0.19.10 | Principal source |
|---|---|---|---|
| Lua ABI | The public API list contained names only; instance methods were not included. | One native callback-registration path records argument ranges and callable identities. Diagnostics supplies a startup contract snapshot and live table/handle inspection. | `Runtime/Entities/LuaValues.cs`, `Runtime/Development/ApiContracts.cs`, `Runtime/Development/DiagnosticsService.cs` |
| Native behavior discovery | `getTypes` included flow nodes and aliases, but `describeTask` always queried the leaf catalog for non-Lua nodes. | Flow descriptors now describe canonical names, permitted fields, required flags and structural constraints. Existing typed task results remain compatible. | `Runtime/Gameplay/Behaviors/BehaviorCompiler.cs`, `BehaviorService.cs` |
| Startup events | An asynchronous `main` could wait for an event that was only delivered after `main` completed. | Pump deferred event subscriptions during pending startup; regular entry and component frame callbacks remain gated on Running. | `Runtime/Core/GameApplication.cs` |
| Operation ownership | Pending operations did not recheck callback authority before polling and did not propagate their owner as the current scope. | Poll under the actual operation owner; cancel instead of polling when that owner's execution guard fails. Cleanup runs through the existing idempotent operation completion path. | `Runtime/Scripting/Scheduling/LuaOperation.cs`, `LuaScheduler.cs` |
| Deferred callbacks | The event bus checked disposal but not execution guards. | Suppress delivery to an expired authority scope. | `Runtime/Events/LuaEventBus.cs` |
| AI/RPC lifetime | An isolated callback could explicitly select an unrelated long-lived scope for tasks, assets or subscriptions. | Mark AI and RPC invocation scopes as restricted and enforce their ancestry in the shared scope resolver, scope closing and task cancellation. UI callbacks retain the existing ability to deliberately allocate to the HUD owner. | `Runtime/Lifetimes/ResourceScope.cs`, `Runtime/Scripting/StageTwoBindings.cs`, `Runtime/Gameplay/Behaviors/Lua/LuaNodeInvocation.cs`, `Runtime/Networking/NetworkService.Wire.cs` |
| Initialization failure | If a VM constructor threw before assignment to `GameApplication`, already-initialized services could miss their cleanup. | Dispose partially initialized service properties before rethrowing; preserve both startup and cleanup exceptions if needed. Presentation registration rolls back initialized services. | `Runtime/Scripting/LuaRuntime.cs`, `Runtime/Presentation/PresentationService.cs` |
| Shutdown | A service cleanup exception could prevent other behavior resources from being released. | Attempt each behavior cleanup and each VM service cleanup independently, aggregate failures; VM disposal is idempotent. Stop pumping later subsystems when an earlier subsystem requests quit. | `Runtime/Gameplay/Behaviors/BehaviorService.cs`, `Runtime/Scripting/LuaRuntime.cs`, `Runtime/Core/GameApplication.cs` |
| Local hierarchy authority | Local hierarchy checks detected descendant NGO objects but not a descendant vendor `INetworkInfo` implementation. | Include inactive descendant vendor network identities in the local-mutation guard. | `Runtime/Networking/NetworkAuthority.cs` |
| Diagnostics | The pending count combined tasks and operations, including completed entries before removal. | Add separate live operation, task, subscription and queued-event counts; preserve the old field. | `Runtime/Development/DiagnosticsService.cs`, `Runtime/Scripting/Scheduling/LuaScheduler.cs`, `Runtime/Events/LuaEventBus.cs` |

The scope restrictions are lifecycle safeguards for trusted game code, not a new security sandbox. They do not revoke all previously obtained entity or service handles, nor secure vendor RPCs. Networked gameplay must still use the existing explicit authority APIs. Resource scopes passed to an explicitly owned UI callback retain their established semantics. The game root scope remains owned by `GameApplication` and is disposed by its cleanup routine. Direct native users of `LuaRuntime` must dispose their supplied root scope as before.

## API reference

See [Lua API guide](LuaApiGuide.md) and the machine-readable [binding index](LuaBindingIndex.json). The index is reproducible with Python 3:

```sh
python Assets/Horizen/Tools/generate_api_index.py
python Assets/Horizen/Tools/generate_api_index.py --check
```

The source inventory identifies 977 literal registration sites in 42 runtime source files: 492 direct native registration sites, 450 handle-helper sites, 32 Lua helper/forwarder contract declarations, and 3 core log registrations. These are **sites**, not unique callable paths. Dynamic registrations, aliases, conditional availability and repeated handles cannot be counted correctly by that scan alone. The VM snapshot describes the actual registered module structure, while handle inspection describes an actual handle without invoking its methods. Raw argument counts include the receiver for a colon call. General parameter names, Lua table option fields, return types and native implementation behavior are still documented in their relevant stage/priority documents or source; the generated index is not a full static type system.

## Cross-system qualification matrix

The following matrix is a source-level integration and remaining-work inventory, not an executed test report.

| Integration | Existing implementation to qualify | Remaining dependency or limitation |
|---|---|---|
| Bootstrap → assets → Lua → shutdown | GameApplication, AssetService, scheduler, scoped module loading and deferred startup events | Actual Unity package compilation, startup failure injection, domain-reload-disabled restart |
| Scenes → entities → game flow | SceneService, GameFlow, managed scopes, native NGO synchronized build scenes | Addressable network scenes and host migration |
| Character → locomotion → animation | CharacterAssembler, Priority 1 ragdolls, runtime property configuration and clip overrides | Authored native Animator Controller graph, optional add-ons, arbitrary prefab reconstruction |
| Character → inventory → combat | Priority 2 six action paths, native item sets, projectiles, loot and asset leases | Arbitrary native modules, stateful equipment transfer and full network replication |
| NGO → roles → gameplay → AI | Priority 3 map operations, admission, logical avatar control, scoped RPC and variable resync | Verified UGS identity, vendor RPC authorization, full remote-player authority, prediction/reconciliation |
| Behavior → gameplay → presentation | Core task maps, Movement Pack/Deathmatch adapters, reactive selectors and task service bridge | Mapping completeness is not behavioral equivalence; exact legacy abort, movement and kit semantics differ |
| Native graph → asset → state | Priority 6 native graph loading, dynamic subgraphs and events, portable checkpoints and VM-local snapshots | Native graph execution online, cross-VM native state and suspended Lua coroutine restoration |
| Input → camera → physics → animation | Priority 7 input users, input profiles, isolated physics worlds, Playables, Timeline | Automatic player/device assignment, full Timeline and camera-view authoring |
| UI → localization → audio → graphics | Priority 8 native controls, templates, scheduled audio, meshes, volumes, compute and HDR | Target-specific native graphics/audio qualification, arbitrary render passes, voice chat |
| Settings → persistence → input/world | Priority 9 settings bundles, CLDR rules, tracked-root checkpoint restore | Automatic reconstruction of UCC, network identities and inventory; distributed/cloud persistence |
| Developer tooling → player build | Project validation, module reload, cooperative checkpoints and standalone build command | Source-line debugging, compiled player tests and target-specific build/Addressables qualification |

## Tests and release gate

New `PriorityTenRuntimeTests` covers native/module/instance contract metadata and replaced callable detection; guarded asset operation cancellation and exact-once release; scope propagation; event guard filtering; explicit Lua scope escape rejection; deferred startup-event delivery before frame callbacks; all advertised behavior descriptions; previous-version manifests. Earlier tests are retained. These tests are **included, not executed** in this packaging environment.

Before Stage 20, run the existing Editor validation and test suites against Unity 6000.6.11f1 with the repository's package set. Rebuild Addressables via Setup Sample Game, including the generated native fixtures. In a real game or qualification fixture, verify all rows of the matrix, including host/client startup and teardown, despawn, reload, vendor migration readiness, re-entry with domain reload disabled, native resource lifetime and IL2CPP stripping. Build at least one standalone graphical player and one headless server. Do not report a pass based solely on syntax checks or task mappings.

Stage 20 remains the complete playable sample game and standalone qualification stage. Existing sample scripts are subsystem demonstrations; this pass does not convert them into a full game. Full vendor parity, external Photon removal and the other gaps identified in Priority 1–9 remain outstanding.
