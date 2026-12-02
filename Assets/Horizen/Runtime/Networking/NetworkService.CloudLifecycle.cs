using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Multiplayer;
using UnityEngine;

namespace Horizen.Networking
{
    /// <summary>Serializes SDK requests and drains late results before allowing another network owner.</summary>
    internal sealed partial class NetworkService
    {
        private DynValue CloudRequest<T>(Func<Task<T>> start, Func<T, DynValue> finish,
            Func<T, bool> ready = null, Func<Task<T>, Task> rollback = null, Action cancel = null, Action release = null)
        {
            if (disposed || !Application.isPlaying) throw new InvalidOperationException("Cloud requests require Play Mode.");
            if (CloudBusy || pending || (cloudNetworkOwner != null && !CloudOwnsNetwork) || (!CloudOwnsNetwork && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)) throw new InvalidOperationException("Another network or cloud operation is pending.");
            cloudRequestOwner = this;
            Task<T> request = null;
            var completed = false;
            var deadline = scheduler.RealTime + 60;
            try
            {
                cloudOperation = scheduler.CreateOperation(root, op =>
                {
                    request ??= start();
                    if (scheduler.RealTime >= deadline) throw new TimeoutException("Cloud request timed out; waiting for native SDK cleanup before retrying.");
                    if (!request.IsCompleted) return;
                    var result = request.GetAwaiter().GetResult();
                    if (ready != null && !ready(result)) return;
                    var value = finish(result);
                    completed = true;
                    op.Complete(value);
                }, () =>
                {
                    cloudOperation = null;
                    if (completed)
                    {
                        try { release?.Invoke(); }
                        finally { cloudRequestOwner = null; }
                    }
                    else
                    {
                        try { cancel?.Invoke(); }
                        finally { cloudDrain = DrainRequest(request, rollback, release); }
                    }
                });
                return scheduler.Token(cloudOperation);
            }
            catch
            {
                cloudRequestOwner = null;
                throw;
            }
        }

        private async Task DrainRequest<T>(Task<T> request, Func<Task<T>, Task> rollback, Action release)
        {
            // SDK 1.1 does not expose cancellation for most session requests. Observe completion,
            // then release any successfully-created session, on Unity's synchronization context.
            try
            {
                if (request != null)
                {
                    try { await request; }
                    catch (Exception exception) { log.Warning("Unity service request ended: " + exception.GetType().Name); }
                }
                if (rollback != null) await rollback(request);
            }
            catch (Exception exception) { log.Warning("Unity service cleanup failed: " + exception.GetType().Name); }
            finally { try { release?.Invoke(); } finally { if (cloudRequestOwner == this) cloudRequestOwner = null; } }
        }

        private DynValue ConnectCloud(Func<Task<ISession>> start, CancellationTokenSource cancellation = null)
        {
            CheckCloudDeployment();
            RequireSignedIn();
            Idle();
            RestoreAdmission();
            if (admissionEnabled) throw new InvalidOperationException("Disable direct ticket admission before using Unity Multiplayer Services.");
            if (cloudGateEnabled && manager.NetworkConfig.PlayerPrefab != null) throw new InvalidOperationException("Gated cloud rooms require explicit spawning, not an automatic player prefab.");
            CheckNetworkSceneStartup();
            if (sceneBusy()) throw new InvalidOperationException("Finish local scene operations before creating or joining a session.");
            if (!(manager.NetworkConfig.NetworkTransport is UnityTransport)) throw new InvalidOperationException("Relay requires UnityTransport.");
            if (manager.NetworkConfig.PlayerPrefab != null)
            {
                if (manager.NetworkConfig.PlayerPrefab.GetComponent<Horizen.Networking.Characters.NetworkRecipeProxy>() != null) throw new InvalidOperationException("A recipe carrier cannot be an automatic player prefab.");
                ValidatePrefab(manager.NetworkConfig.PlayerPrefab);
            }
            if (MultiplayerService.Instance.Sessions.Count != 0) throw new InvalidOperationException("Leave existing SDK sessions before connecting through Horizen.");
            cloudNetworkOwner = this;
            cloudConnecting = true;
            role = "connecting";
            try
            {
                return CloudRequest(start, session =>
                {
                    if (cloudGateEnabled && !manager.IsHost) throw new InvalidOperationException("Cloud admission configuration is host-only.");
                    cloudSession = session;
                    lastSessionId = session.Id;
                    cloudConnecting = false;
                    ownsSession = true;
                    role = manager.IsHost ? "host" : "client";
                    StartWire();
                    lastCloudState = null;
                    var result = SessionSnapshot(session);
                    var status = Status(); status.Table.Set("pending", DynValue.False); Emit("network.started", status);
                    Emit("network.sessionJoined", result);
                    QueueRole("onSessionJoined", SessionSnapshot(session), wireScope);
                    return result;
                }, session =>
                {
                    if (session == null || manager == null || manager.ShutdownInProgress) throw new InvalidOperationException("MPS session networking failed to start.");
                    // A lobby without a native NGO connection is not a usable game session.
                    return manager.IsListening && manager.IsConnectedClient;
                }, RollbackConnection, cancellation == null ? null : (Action)cancellation.Cancel, cancellation == null ? null : (Action)(() => { matchmakingCancellation = null; cancellation.Dispose(); }));
            }
            catch
            {
                cloudConnecting = false;
                cloudNetworkOwner = null;
                role = "offline";
                throw;
            }
        }

        private DynValue ReconnectCloud(string id)
        {
            CheckCloudDeployment();
            RequireSignedIn();
            if (!CloudOwnsNetwork) return ConnectCloud(() => MultiplayerService.Instance.ReconnectToSessionAsync(id));
            if (CloudBusy || cloudSession == null || cloudSession.Id != id || manager == null || manager.IsListening || manager.ShutdownInProgress || sceneBusy())
                throw new InvalidOperationException("Reconnect requires the retained session and a fully stopped NGO connection.");
            CheckNetworkSceneStartup();
            var retained = cloudSession;
            cloudConnecting = true; role = "connecting";
            try
            {
                return CloudRequest(async () => { await retained.ReconnectAsync(); return retained; }, session =>
                {
                    cloudConnecting = false; ownsSession = true; role = manager.IsHost ? "host" : "client";
                    StartWire();
                    var snapshot = SessionSnapshot(session);
                    var status = Status(); status.Table.Set("pending", DynValue.False); Emit("network.started", status); Emit("network.sessionJoined", snapshot);
                    QueueRole("onSessionJoined", SessionSnapshot(session), wireScope);
                    return snapshot;
                }, session => manager != null && manager.IsListening && manager.IsConnectedClient && !manager.ShutdownInProgress,
                request => { cloudConnecting = false; ShutdownCloudTransport(); return Task.CompletedTask; });
            }
            catch { cloudConnecting = false; role = "offline"; throw; }
        }

        private async Task RollbackConnection(Task<ISession> request)
        {
            try
            {
                // No foreign SDK sessions were present at entry. If the SDK failed after creating
                // membership, clean that up too. Never leave sessions from an unrelated system.
                var candidates = request != null && request.Status == TaskStatus.RanToCompletion && request.Result != null
                    ? new[] { request.Result }
                    : request == null ? Array.Empty<ISession>() : MultiplayerService.Instance.Sessions.Values.ToArray();
                foreach (var session in candidates)
                {
                    cloudSession = session;
                    lastSessionId = session.Id;
                    await session.LeaveAsync();
                    cloudSession = null;
                }
            }
            finally
            {
                cloudConnecting = false;
                ShutdownCloudTransport();
                if (cloudSession == null && cloudNetworkOwner == this) cloudNetworkOwner = null;
            }
        }

        private void ShutdownCloudTransport()
        {
            if (CloudOwnsNetwork && manager != null && manager.IsListening && !manager.ShutdownInProgress) manager.Shutdown();
            Shutdown();
        }

        private DynValue LeaveCloud(bool delete = false)
        {
            if (!CloudOwnsNetwork || cloudSession == null) throw new InvalidOperationException("No active Unity session to leave.");
            var session = cloudSession;
            return CloudRequest(async () =>
            {
                if (delete) await session.AsHost().DeleteAsync();
                else await session.LeaveAsync();
                cloudSession = null;
                ShutdownCloudTransport();
                return true;
            }, _ =>
            {
                ReleaseCloudReservation();
                Emit("network.sessionLeft", TextOrNil(lastSessionId));
                QueueRole("onSessionLeft", TextOrNil(lastSessionId), root);
                Emit("network.stopped", DynValue.True);
                return DynValue.True;
            }, _ => manager == null || (!manager.IsListening && !manager.ShutdownInProgress),
            async request =>
            {
                // A cancelled Lua wait cannot undo successful service-side leave.
                if (request != null && request.Status == TaskStatus.RanToCompletion)
                {
                    while (manager != null && (manager.IsListening || manager.ShutdownInProgress)) await Task.Yield();
                    ReleaseCloudReservation();
                }
            });
        }

        private void ReleaseCloudReservation()
        {
            if (cloudNetworkOwner == this) cloudNetworkOwner = null;
            lastCloudState = null;
        }

        private double nextCloudPoll;
        private string lastAuthState;
        private void PollCloud()
        {
            if (disposed || CloudBusy || scheduler.RealTime < nextCloudPoll) return;
            nextCloudPoll = scheduler.RealTime + 0.5;
            try
            {
                var auth = AuthStatus();
                var id = auth.Table.Get("playerId");
                var authState = auth.Table.Get("initialized").Boolean + ":" + auth.Table.Get("signedIn").Boolean + ":" + auth.Table.Get("authorized").Boolean + ":" + (id.IsNil() ? "" : id.String);
                if (authState != lastAuthState) { lastAuthState = authState; Emit("network.authChanged", auth); }
                if (cloudSession == null || cloudConnecting) return;
                // Deterministic signature of visible state; no polling HTTP requests are made here.
                var builder = new System.Text.StringBuilder();
                void Append(string value) { value ??= ""; builder.Append(value.Length).Append(':').Append(value); }
                Append(cloudSession.Name); Append(cloudSession.Host); Append(cloudSession.IsPrivate.ToString());
                Append(cloudSession.IsLocked.ToString()); Append(cloudSession.MaxPlayers.ToString()); Append(cloudSession.State.ToString());
                Append((manager != null && manager.IsListening && manager.IsConnectedClient).ToString());
                foreach (var player in cloudSession.Players.OrderBy(p => p.Id, StringComparer.Ordinal))
                {
                    Append("player"); Append(player.Id);
                    if (player.Properties != null) foreach (var pair in player.Properties.OrderBy(p => p.Key, StringComparer.Ordinal)) { Append("property"); Append(pair.Key); Append(pair.Value?.Value); }
                }
                Append("session-properties");
                if (cloudSession.Properties != null) foreach (var pair in cloudSession.Properties.OrderBy(p => p.Key, StringComparer.Ordinal)) { Append(pair.Key); Append(pair.Value?.Value); }
                var signature = builder.ToString();
                if (signature != lastCloudState)
                {
                    lastCloudState = signature;
                    Emit("network.sessionChanged", SessionSnapshot(cloudSession));
                }
            }
            catch (Exception exception) { if (!overflow) { overflow = true; log.Warning("Session snapshot unavailable: " + exception.GetType().Name); } }
        }

        private async Task DisposeCloudThenNative()
        {
            try
            {
                cloudOperation?.Dispose();
                if (cloudDrain != null) await cloudDrain;
                if (CloudOwnsNetwork && cloudSession != null)
                {
                    try { await cloudSession.LeaveAsync(); }
                    catch (Exception exception) { log.Warning("Could not leave Unity session during shutdown: " + exception.GetType().Name); }
                    cloudSession = null;
                }
            }
            finally
            {
                try { if (CloudOwnsNetwork) ShutdownCloudTransport(); }
                catch (Exception exception) { log.Warning("Cloud transport shutdown failed: " + exception.GetType().Name); }
                ReleaseCloudReservation();
                try { DisposeNative(); }
                catch (Exception exception) { log.Warning("Network shutdown cleanup failed: " + exception.GetType().Name); }
            }
        }
    }
}
