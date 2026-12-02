# Completion pass 2, Priority 4 — Multiplayer authority and player control

Version 0.19.14. Baseline: 0.19.13 Priority 3. The implementation extends the existing NGO and MPS systems; it does not replace the Unity services SDK or native UCC simulation. Existing native prefab layouts and Unity GUIDs are preserved. All changes in this archive are under `Assets/Horizen`.

## Security boundary

**Not production security certification.** Horizen's Lua wire protocol now has stronger admission and possession safeguards, but external NGO/UCC package RPCs and named-message handlers are not intercepted. Do not expose this build to untrusted players before vendor ingress review, secure authentication/ticket delivery and real multiplayer qualification. No claim is made that a bearer ticket itself proves the holder's Unity Authentication identity.

### Direct admission

```lua
Network.Admission.configure({tickets={},maxClients=16})
local ticket = Network.Admission.issue("player-123",120)
-- Send this opaque credential to the intended player through a trusted, secure channel.
await(Network.startServer({port=7777}))
```

Client: `await(Network.startClient({address="127.0.0.1",port=7777,ticket=ticket}))`, then `await(Network.awaitReady())`. Named tickets are generated from 32 cryptographically random bytes, stored as SHA-256 digests, expire using scheduler real time, and are consumed once in native NGO connection approval before object synchronization. Lifetime 0–600 seconds (strictly greater than zero). A new ticket for the same subject invalidates the old unused ticket; an already admitted subject cannot receive another until disconnected/revoked. Subject is an issuer-defined identifier (1–128 ASCII letters, numbers, underscores, dots, colons, at signs or hyphens). Existing manually configured anonymous tickets still work, but do not supply a named identity. Host-local control is trusted without a ticket. Pending named and legacy tickets share a 256-ticket limit; the existing maximum client limit also applies. `Network.Admission.getIdentity(peerId)` returns `{subject,source}` only for a ready named peer; host-local identity is not synthesized. `Network.Admission.revokeIdentity(subject)` invalidates outstanding credentials and disconnects an admitted subject. The status table includes `identified` and `cloudGate`. Never log tickets or put them into public session/player properties. NGO connection approval payloads do not themselves provide authenticated encryption; use a trusted network or an appropriate secure transport and external credential provisioning.

### Optional MPS roster-ticket gate

Host configures `Network.Admission.configureCloud([timeout])` before `Network.Rooms.create`. Timeout defaults to 45 seconds and ranges from 10 to 120 seconds. This mode is mutually exclusive with direct admission; the host cannot have an automatic NGO player prefab. After a peer joins the MPS room, a trusted issuer must independently verify that player's identity and securely deliver the host-generated `Network.Admission.issue(ugsPlayerId,ttl)` ticket. The host checks the current SDK roster and binds the credential to its room ID. The client uses `Network.Admission.setCloudTicket(ticket)` before Lua readiness, then awaits readiness. It can supply the credential after the SDK join returns; `Network.awaitReady(timeout)` can wait up to 60 seconds. The server consumes the ticket in the initial Lua Hello handshake, associates the actual NGO sender ID with that subject, and requires membership in the currently observed SDK roster. This prevents simple self-assertion of a player ID. The server does not expose new peers through its gameplay connected callbacks or `getClients()` until the gate accepts them. Missing, expired and revoked admissions cannot become ready; timed-out peers are disconnected. Roster removal revokes control and disconnects the peer when the SDK roster reflects the change; SDK refresh latency remains possible. Reconnection requires a fresh ticket. The host uses `Network.Admission.disable()` while offline to reset the mode.

This gate is **after native NGO connection and object synchronization** because the existing MPS networking integration owns connection establishment. It is not a native connection-approval replacement. It neither retrieves nor validates UGS access tokens against an external trusted backend. The game/operator must provide verified ticket issuance and delivery, and the installed SDK/Relay/network package must be independently hardened. Ungated MPS sessions retain their previous behavior. Gated direct/cloud sessions reject client-owned or player-object UCC spawning through Horizen; server-owned non-player avatars use logical possession instead. Existing vendor-authored scene objects and external spawn paths still require auditing.

## Logical possession

```lua
-- Server: supply an authored, visible, ready server-owned non-player UCC avatar.
Network.Control.assign(peerId,avatar,{
    requireIdentity=true,
    look=true, aim=true,
    combat={{slot=0,action=0}},
    abilities={3}, -- example only: inspect the actual authored manual ability index
    equipment={{id=7001,group=0}},
    collectRadius=2, collectMask=-1
})
```

The third argument is optional. Empty policy preserves movement-only behavior. `validatePolicy(options)` validates shape and bounds without starting networking. Policy fields: `requireIdentity`, `look`, `aim`, `combat` (up to 32 zero-based slot/action pairs), `abilities` (up to 32 one-based ordinary ability indices pinned to actual native instances), `equipment` (up to 32 native item ID and zero-based group pairs), `collectRadius` (0–5 m; zero disables), `collectMask` (signed 32-bit obstruction mask; default all layers). Grant requires one peer and one avatar not already assigned, a ready `CharacterReplication`, server ownership, visibility, an initialized native look source, no local player locomotion handler, and an authored manual `ScriptMovementAbility`. Look-enabled assignments specifically require the active `LocalLookSource`. Authorized ordinary abilities must have manual start and stop and cannot be navigation, item or scripted movement abilities; the server must choose only appropriate game abilities. Combat assignments require idle native item abilities at grant. Do not use a generic index allowlist to grant arbitrary custom gameplay authority.

### Client input

```lua
Network.Control.input({horizontal=0,forward=1,
    look=Vector3.new(0,0,1),aim=true,
    use={slot=0,action=0,active=true}})
```

Call each client update with current desired input; client pacing is 20 Hz, server minimum interval 40 ms. Movement input is clamped by native scripted movement, and look direction is validated and angular-rate-limited (360 degrees/sec, pitch approximately ±85 degrees relative to native up). Origin and target point are determined on the server, not supplied by the client. The temporary native look target is restored/destroyed on release; the existing vendor look-source replication remains responsible for remote visuals. `move(horizontal,forward)` remains available. Zero axes keep a valid heartbeat. Held aim and use renew their own 350 ms leases independently of movement; omitting them does not renew them, and `active=false` explicitly releases the matching ability if started by this assignment. A missing heartbeat stops movement and all abilities started by possession. Failed native stop attempts are retried; a revoked avatar with a stop failure is quarantined from new logical grants and Horizen AI until cleanup succeeds or native authority disappears. Native code may still refuse to stop; this is not a hard guarantee against arbitrary vendor side effects.

### Discrete requests

`Network.Control.request(command,options)` returns a sequence ID string if sent, or nil if locally rate limited (10 Hz). Requires an active heartbeat, current assignment generation, increasing command sequence, readiness, visibility, correct server role, current authority and the per-assignment allowlist. `network.controlResult` event reports `{sequence,command,accepted}`; accepted means a native request was accepted, not that a shot hit or animation completed. Malformed or stale packets can be silently discarded. All commands are bound to the sender's assigned avatar, never a client-provided character ID. Request schemas:

| Command | Options | Validation |
|---|---|---|
| aim | active (boolean) | Explicit policy; exactly one native Aim ability |
| use | slot, action, active | Allowed pair, equipped action on start, unambiguous native Use ability; 350 ms lease |
| reload | slot, action | Allowed pair, equipped action, native Reload ability; heartbeat remains required |
| ability | index, active | Allowlisted pinned ordinary manual ability, 350 ms lease |
| equip | id, group, active | Allowlisted canonical item already owned, valid native item set; release controlled actions first |
| collect | objectId (canonical decimal string) | Enabled radius, visible same-scene canonical stack loot, bounded obstruction raycast and native capacity |

Ordinary held abilities must be renewed by request if intended to stay active. No client-provided damage, health, spawn, teleport, inventory quantity, ownership or hit result fields are accepted. A native wildcard item ability must match exactly one active action slot on start. Network and client timing do not constitute prediction or lag compensation; inputs and commands still use reliable sequenced wire delivery and may be delayed under congestion.

### Local camera and HUD

`Network.Control.getLocalStatus()` returns assignment metadata (`assigned`, `generation`, `objectId`). `getLocalView()` reads current replicated root position and rotation. `getLocalState()` returns a detached copy of a bounded private HUD snapshot from the server at up to 5 Hz: generation, accepted input sequence, look direction, and up to eight equipped allowed shootable action rows (`slot`, `action`, `clip`, `capacity`, `reserve`, `reloading`). Only the assigned peer receives this packet; old generation packets are discarded. This does not grant full private inventory visibility. `attachCamera(camera,offset)` attaches an owned local generic camera (no UCC CameraController) to the currently visible assigned avatar, with a local look-relative offset of up to 20 m. It follows the replicated position and last accepted server look direction; no collision avoidance, prediction or native UCC camera possession. The camera must be made active by the game. `detachCamera()` stops following without destroying the camera or restoring its previous transform. Grant change, revoke, despawn and session teardown detach it. `Network.Control.revoke(peerId)` releases possession; native NGO ownership is unchanged. Scene synchronization, disconnect, death, invisibility or authority loss also revoke control. The game must explicitly reassign after recovery. `Samples/Scripts/network_priority4_qualification.lua` contains optional client/server helpers; register it as an Addressable module if needed. The default sample remains offline.

## Vendor security findings and audit

The repository's cached GreedyVox integration inspected for this pass contains `Runtime/Scripts/Character/NetCodeCharacter.cs` with a server `PushRigidbodyRpc` that accepts a network-object reference and force and applies a velocity change without an apparent sender authorization check in its method body. `NetCodeLookSource.cs` registers a named-message handler that passes the reader directly to deserialization without an apparent sender check in that callback. Actual NGO package semantics and every ingress must be independently inspected. Do not treat Horizen's allowlist as a fix for these paths. In Unity run **Horizen > Networking > Audit Vendor Authority Ingress** to inventory the installed integration's server/authority RPC and named-message sites in `Library/Horizen/VendorAuthorityIngress.txt`. This is a candidate scanner, not a security analyzer. No vendor source or external package has been changed. Harden the installed package in a separately reviewed project change; check sender ownership, role, object references, visibility, rate limits and bounded payloads for every ingress, including scene objects and client-owned objects. Disable any path not needed by server-owned gameplay.

## Qualification and outstanding work

Run `CompletionTwoPriorityFourTests` (policy shape, offline rejection, lifecycle restrictions and previous manifest), `CompletionTwoPriorityFourNetworkTests` (actual approval callback invoked with synthetic peer IDs, and real NGO host lifecycle), and existing networking tests. The approval test is not a transport integration test. To qualify gameplay, prepare and register an authored UCC NPC prefab with the existing Network Character Setup command, then use two separate Unity processes to grant, move, look, aim, fire, reload, equip, interact, collect, release and reassign. Check spoofed generation/sequence, unlisted abilities/items, invisible/dead avatar, lost release/heartbeat, line-of-sight, duplicate/expired/replayed ticket, disconnection, scene transitions, observer privacy and private HUD consistency. Qualify MPS roster gate with a real authorized room and an independent identity issuer. Rebuild Addressables on all peers, and run vendor ingress review and standalone IL2CPP tests. The new wire kinds are appended, preserving previous numeric values; use the same engine version on all peers. Old peers do not support expanded commands or the cloud ticket gate.

Prediction/reconciliation, lag compensation, authoritative UGS token verification and secure credential delivery, pre-synchronization cloud admission, arbitrary client-owned native UCC ownership transfer, native UCC camera prediction, complete vendor RPC hardening and real two-peer execution are still outstanding. The package contains implementation and tests, not a tested production-secure multiplayer system. No Unity installation/compiler was available in the packaging environment.
