# Completion pass 3, Priority 5 — Multiplayer security and responsiveness (0.19.25)

This pass builds on 0.19.24's visual recipe carriers, the server-local UCC simulation and named admission. No vendor package, project manifest or external asset is modified. The native NGO protocol version is now 25; rebuild both endpoints. Older game manifests remain accepted, but older executable versions are not supported peers.

## External issuer admission

The existing direct one-use local tickets and development-profile MPS roster gate remain available. An opt-in signed-only direct admission mode verifies credentials issued by a trusted external service **before NGO object synchronization**. Prefer the `recipeDirect` deployment policy for the restricted carrier-only topology; signed tickets do not remove the native vendor ingress risks of the development policy.

```lua
-- Dedicated server: provision HORIZEN_ADMISSION_KEY and
-- HORIZEN_ADMISSION_AUDIENCE in the server process environment.
Network.Admission.configureSignedFromEnvironment(16)
await(Network.startServer({port=7777,listenAddress="127.0.0.1"}))
await(Network.awaitReady())
```

`configureSigned({key=...,audience=...,maxClients=16})` is also available for trusted server configuration. Do not embed the issuer key in a game manifest, Lua asset, client build, save, log or command line. The fixed environment-based adapter avoids exposing the key to Lua. The server and its trusted issuer share a random 32-byte key in canonical unpadded base64url, plus a unique 16–96-character ASCII deployment audience. Rotate both on each server process/session. A configured audience cannot be reused in the same engine VM (up to 256 configurations); stopping a signed session discards its verifier and requires fresh configuration before another direct start. Explicitly disabling or changing admission retains the pre-existing administration semantics.

The issuer must authenticate the player using a trusted identity provider and authorize them for this specific deployment **before** issuing a credential. `Tools/admission_issuer.py` is a minimal Python integration helper, not a public identity-verification service or an HTTP endpoint. Its `new_deployment()` returns a random key and audience. `issue(key,audience,verified_subject,ttl=60)` accepts only an already authenticated/authorized subject. The issuer owns the UGS/platform token verification, game authorization, rate limiting and key lifecycle. Never accept an arbitrary client-supplied subject as verified.

Wire token format: `hz1.<subject64>.<expiryUnixSeconds>.<nonce64>.<signature64>`. HMAC-SHA256 signs the UTF-8 concatenation of the configured audience, a newline, and the first four dot-separated fields. Subjects use the existing admission grammar (1–128 ASCII letters/digits/underscore/dot/colon/at/hyphen); nonce is 16 random bytes, signature 32 bytes, expiry must be in the next 1–120 seconds. Canonical base64url and invariant expiry are required; the signed payload is limited to 384 bytes. The verifier compares all 32 signature bytes, checks the audience, rejects expired/future-window violations and rejects already admitted subjects. A credential is consumed atomically on successful preapproval, even if the subsequent connection fails. Nonces are retained until expiration; capacity 4096 unexpired tokens, fail closed on saturation. Wall-clock rollback cannot revive an expired credential within the same verifier. Revocation blocks future credentials for the subject for the current verifier, removes existing reservation and disconnects that subject; revocation overflow blocks new signed admissions. Session keys are cleared on disposal. This is session-local, not a distributed replay store.

Client connection uses the normal direct API with a credential delivered by the external issuer:

```lua
-- credential must come from the authenticated issuer, never from a client-generated identity.
await(Network.startClient({address="127.0.0.1",port=7777,ticket=credential}))
await(Network.awaitReady())
```

For automated/headless deployment, put the credential in `HORIZEN_ADMISSION_TICKET` and call `await(Network.Admission.connectFromEnvironment({address="127.0.0.1",port=7777}))`. This consumes the local environment copy and passes the credential directly to the existing start operation. The transient native connection payload is cleared after Lua readiness or admission restoration; this does not guarantee all managed/native copies of the string have been erased. No secret is included in the launch options API. On the server, `Network.Admission.getIdentity(peer).source` is `signedIssuer` for accepted signed credentials. `getStatus().signed` describes whether a verifier is currently configured. The 20-second Lua-readiness deadline applies to signed-only sessions even under the development policy.

**Transport security limitation:** credentials are bearer tokens, not encrypted session channels or proof-of-possession keys. Use a protected issuer channel and a protected game transport/network (for example a trusted private network) before exposing the service. The default direct UnityTransport configuration does not establish TLS/DTLS or authenticate the server. Credential theft before consumption remains possible on unprotected transports. This pass does not independently validate UGS JWTs, provide a production credential broker, implement MPS pre-sync admission, or complete the upstream vendor security review. Local host is trusted by the existing host policy. Signed mode refuses local ticket issuance and unsigned credentials, and fails closed if restarted without a new verifier.

## Movement responsiveness and reconciliation

`ControlInput` (continuous movement/look and held actions) and new `ControlPose` messages use NGO unreliable sequenced delivery with a 1024-byte cap. Reliable grants, command acknowledgements and private HUD snapshots retain their existing channel. Existing 20 Hz client send limit, server validation, generation checks and 350 ms input/held lease remain. Games must send continuous input heartbeats, including when stopping; a lost release converges via the subsequent heartbeat or the server lease. Discrete commands remain reliable.

The server sends the assigned client a native authoritative position/rotation and accepted input sequence at up to 10 Hz for recipe carriers. An optional client prediction layer maintains up to 16 local input samples, discards acknowledged samples, replays the remaining samples over a maximum 150 ms horizon, and corrects toward the latest server pose. A 3 m pose discontinuity snaps and clears pending replay. Predicted offsets are clamped to a configurable maximum (1.5 m upper limit); stale pose samples fall back to the actual observed carrier after 500 ms. It does not predict unacknowledged combat or change collision, health, movement abilities, animation gameplay, authoritative transforms or network ownership.

```lua
Network.Control.configurePrediction({enabled=true,speed=5,maxOffset=1,correctionRate=18,visual=true})
local prediction = Network.Control.getPredictedView()
if prediction then
    Log.info(prediction.pending)
end
```

Options: `enabled` required, `speed` (positive, up to 12 m/s), `maxOffset` (positive, up to 1.5 m), `correctionRate` (5–40/s), `visual` (default false). `getPredictedView()` returns nil until a current recipe grant has a fresh accepted pose, otherwise position, rotation, acknowledged sequence string, and pending sample count. The existing `getLocalView` continues to expose the observed native carrier pose. Attached generic local cameras can follow the predicted position; optional visual offset displaces only the inert reconstructed visual child, never the NGO root. Host-local/native authored character control is not predicted. Grant changes, disconnect and shutdown reset transient prediction; configure again after reconnect. The linear replay is cosmetic and can disagree with native UCC acceleration, collisions, root motion, gravity, abilities and movement type. It is **not deterministic native simulation rollback or full movement reconciliation**.

## Bounded historical targeting

```lua
-- Trusted server game code only.
Network.Control.configureHistory({enabled=true,radius=0.5,height=1,occlusionMask=-1})
local candidate = Network.Control.queryHistory(peer,0.1,30)
if candidate then
    -- A diagnostic candidate only; game rules and native hit confirmation still apply.
    Log.info(candidate.distance)
end
```

Records up to twelve root-center/aim samples per live recipe simulation at 20 Hz; interpolates only within the retained sample interval (75 ms tolerance for the latest sample), with a maximum query age of 250 ms and range of 100 m. Tracks are removed on despawn/authority loss or scene fault; sampling gaps over 150 ms, large position discontinuities and engine teleport operations invalidate prior history. Shooter origin and direction are sampled from the validated native look source and server-approved aim; a caller cannot supply an arbitrary ray or a target identity. Shooter must have a current valid look-enabled assignment, an unexpired input lease and matching control generation. Candidates must still be live, authoritative and visible to that peer. Each uses a configurable approximate sphere (radius up to 1 m, center height 0–3 m). A bounded current-world occlusion raycast rejects obstruction or buffer overflow. This returns a candidate handle, distance, age, recorded origin/direction and `approximate=true`, or nil. It does not rewind colliders, compute exact per-bone hitboxes, test historical moving cover, resolve teams, apply damage, change ammo, or authorize a native shot. Treat it as a bounded historical query building block, not full native weapon lag compensation. It deliberately requires trusted server lifecycle authority rather than being callable by arbitrary restricted RPC callbacks. The server game chooses the age; no automatic RTT compensation is introduced.

## Named reconnect retention

```lua
-- Trusted server, after named admission and ordinary assignment.
Network.Control.assign(peer,carrier,{look=true,requireIdentity=true})
Network.Control.enableReconnect(peer,60)
```

`enableReconnect(peer,graceSeconds)` reserves the exact live server-owned recipe avatar and its existing allowlist for the named subject (maximum grace 3600 s). While valid possession continues, retention is renewed; on disconnect its grace starts. Input and held abilities are stopped using existing native cleanup/quarantine before another grant. After a fresh credential for the same subject passes admission and Lua handshake, a reclaim attempt is queued for up to five seconds (bounded retries every 250 ms). A successful grant receives a new control generation and emits `network.controlReclaimed` on the server; normal `network.localControlChanged` arrives at the client. No other subject can possess a reserved avatar. The source simulation must still be present, alive, ready, visible, server-owned, and free from conflicting control/quarantine. No old peer ID, old command sequence, pending RPC, or owner-only variable is transferred. Owner-only variables are removed on disconnect by the existing variable path; game code may republish them for the new admitted peer.

`Network.Control.getReconnectStatus(subject)` reports remaining retention, carrier and connected control status on the server, or nil. Explicit control revoke cancels automatic retention for that connected subject; `Network.Recipes.releaseIdentity(subject)` or `Network.Admission.revokeIdentity(subject)` releases a disconnected reservation. Manual `reserveIdentity` and `reclaim` remain available. Recovery never automatically obtains a new credential or initiates a new client transport session: the game must authenticate/reconnect. Native AI may be attached during the disconnected interval using the existing AI authority path and is stopped by normal possession reassignment. No host migration, process restart recovery, account service, or native ownership transfer is implemented. Existing server world archives can be used separately to reconstruct supported idle recipe state after a process restart.

## Qualification

Run `Horizen > Setup Sample Game` and rebuild Addressables. For the loopback strict-policy fixture, set the game manifest's `scripts.entryPoint` to `scripts/network_priority25_qualification`, `deployment.networkPolicy` to `recipeDirect`, and use an adequate startup timeout (120 seconds) for both player builds. Rebuild the server and client from the same revision, then execute:

```bash
python Assets/Horizen/Tools/qualify_players.py \
  --server /path/to/server \
  --client /path/to/client \
  --logs /path/to/new-logs \
  --signed-reconnect --port 18825 --timeout 120
```

The harness makes a random loopback-only deployment issuer, passes the key only to the server and launches first, replay and fresh-credential clients. It requires successful first-peer prediction/acknowledgement, a retained avatar, rejection of the replay attempt, automatic reclaim under the same named identity, unchanged carrier ID and no inherited private variable. All child exit codes and log markers must match. This fixture is not production authentication; its hard-coded subject is authorized only by the local test harness. Existing non-signed fixtures retain their original launcher mode.

`CompletionThreePriorityFiveTests` adds six EditMode tests for verifier replay, expiry, wrong audience, signature/eligibility, clock rollback, the Python issuer's known vector, prediction bounds/acknowledgement, history interpolation/discontinuities and API validation. Python unit tests cover issuer format and process-launch orchestration (including mock signed reconnect isolation). Unity compilation, Unity tests and actual multi-process/native network operation have not been run in the packaging environment. Native simulation replay, full weapon lag compensation, loss/jitter qualification, independently verified UGS admission, production MPS server allocation, encrypted game transport, upstream vendor authorization and host migration remain outstanding.
