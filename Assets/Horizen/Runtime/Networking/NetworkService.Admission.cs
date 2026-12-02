using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using MoonSharp.Interpreter;
using Horizen.Networking.Scripting;
using Unity.Netcode;
using static Horizen.Entities.LuaValues;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        private readonly HashSet<string> tickets = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<ulong> admitted = new HashSet<ulong>();
        private readonly Dictionary<string, AdmissionTicket> namedTickets = new Dictionary<string, AdmissionTicket>(StringComparer.Ordinal);
        private readonly Dictionary<ulong, string> identities = new Dictionary<ulong, string>();
        private readonly HashSet<ulong> announcedCloudPeers = new HashSet<ulong>();
        private readonly Dictionary<ulong, double> cloudDeadlines = new Dictionary<ulong, double>();
        private bool cloudGateEnabled;
        private string cloudTicket;
        private double cloudAdmissionTimeout = 45;
        private bool admissionEnabled, admissionInstalled;
        private SignedAdmissionTickets signedAdmission;
        private bool signedRequired;
        private readonly HashSet<string> issuerAudiences = new HashSet<string>(StringComparer.Ordinal);
        private int admissionLimit = 16;
        private byte[] previousConnectionData;
        private bool previousApproval;

        /// <summary>Optional direct-session single-use ticket admission before NGO object synchronization.</summary>
        private void RegisterAdmission(Table network)
        {
            var module = new Table(script);
            network.Set("Admission", DynValue.NewTable(module));
            Bind(module, "configure", 1, 1, a =>
            {
                if (requireSignedAdmission) throw new InvalidOperationException("Unsigned ticket configuration is disabled by the game manifest.");
                Idle(); RestoreAdmission();
                var options = Table(a[0]);
                if (options.MetaTable != null) throw new ArgumentException("Expected plain admission options.");
                foreach (var pair in options.Pairs)
                    if (pair.Key.Type != DataType.String || pair.Key.String != "tickets" && pair.Key.String != "maxClients") throw new ArgumentException("Unknown admission option.");
                var list = Table(options.Get("tickets"));
                if (list.MetaTable != null || list.Length > 256 || list.Pairs.Count() != list.Length) throw new ArgumentException("Expected at most 256 dense one-use tickets.");
                var next = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 1; i <= list.Length; i++) if (!next.Add(HashTicket(TicketBytes(String(list.Get(i)))))) throw new ArgumentException("Duplicate ticket.");
                var limit = options.Get("maxClients").IsNil() ? 16 : Gameplay.StageNineValues.Integer(options.Get("maxClients"), 1, 256);
                if (recipeDirect && next.Count != 0) throw new InvalidOperationException("Recipe-direct deployment accepts named tickets only.");
                ClearSignedAdmission(); signedRequired = false;
                tickets.Clear(); namedTickets.Clear(); foreach (var hash in next) tickets.Add(hash);
                admissionLimit = limit; admissionEnabled = true; cloudGateEnabled = false; cloudTicket = null;
                return DynValue.True;
            });
            Bind(module, "configureSigned", 1, 1, a =>
            {
                var options = Table(a[0]); ControlAdmissionKeys(options);
                var limit = options.Get("maxClients").IsNil() ? 16 : Gameplay.StageNineValues.Integer(options.Get("maxClients"), 1, 256);
                return ConfigureSigned(String(options.Get("key")), String(options.Get("audience")), limit);
            });
            Bind(module, "configureSignedFromEnvironment", 0, 1, a => ConfigureSigned(
                Environment.GetEnvironmentVariable("HORIZEN_ADMISSION_KEY"), Environment.GetEnvironmentVariable("HORIZEN_ADMISSION_AUDIENCE"),
                a.Count == 0 ? 16 : Gameplay.StageNineValues.Integer(a[0], 1, 256)));
            Bind(module, "connectFromEnvironment", 1, 1, a =>
            {
                var options = Table(a[0]);
                if (options.MetaTable != null || options.Pairs.Any(pair => pair.Key.Type != DataType.String || !new[] { "address", "port", "timeout" }.Contains(pair.Key.String))) throw new ArgumentException("Unexpected signed connection field.");
                var credential = Environment.GetEnvironmentVariable("HORIZEN_ADMISSION_TICKET");
                if (!SignedAdmissionTickets.IsTransportToken(credential)) throw new InvalidOperationException("A signed admission credential is required in the process environment.");
                var copy = new Table(script);
                foreach (var pair in options.Pairs) copy.Set(pair.Key, pair.Value);
                copy.Set("ticket", DynValue.NewString(credential));
                // Consume the process-local copy; a new credential is needed for each attempt.
                Environment.SetEnvironmentVariable("HORIZEN_ADMISSION_TICKET", null);
                return Start("client", copy);
            });
            Bind(module, "disable", 0, 0, a => { RequireIdleNetwork(); RestoreAdmission(); ClearSignedAdmission(); signedRequired = false; tickets.Clear(); namedTickets.Clear(); identities.Clear(); admissionEnabled = cloudGateEnabled = false; cloudTicket = null; return DynValue.True; });
            Bind(module, "configureCloud", 0, 1, a =>
            {
                CheckCloudDeployment();
                Idle(); RestoreAdmission();
                var timeout = a.Count == 1 ? Gameplay.StageNineValues.Positive(a[0], 120) : 45;
                if (timeout < 10) throw new ArgumentException("Cloud admission timeout must be at least 10 seconds.");
                ClearSignedAdmission(); signedRequired = false; admissionEnabled = false; tickets.Clear(); namedTickets.Clear(); identities.Clear(); cloudTicket = null;
                cloudGateEnabled = true; cloudAdmissionTimeout = timeout; return DynValue.True;
            });
            Bind(module, "setCloudTicket", 1, 1, a =>
            {
                CheckCloudDeployment();
                if (admissionEnabled || cloudGateEnabled || manager != null && manager.IsListening && (manager.IsServer || !CloudOwnsNetwork || wireReady))
                    throw new InvalidOperationException("Cloud ticket is for a joining client before Lua readiness.");
                var value = String(a[0]); TicketBytes(value); cloudTicket = value; nextHello = 0; return DynValue.True;
            });
            Bind(module, "issue", 2, 2, a => IssueTicket(Identity(a[0]), Gameplay.StageNineValues.Positive(a[1], 600)));
            Bind(module, "getIdentity", 1, 1, a =>
            {
                Server(); var peer = ParseId(a[0]);
                return identities.TryGetValue(peer, out var subject) && PeerReady(peer) ? Row(("subject", DynValue.NewString(subject)), ("source", DynValue.NewString(cloudGateEnabled ? "cloudRosterTicket" : signedAdmission != null ? "signedIssuer" : "directTicket"))) : DynValue.Nil;
            });
            Bind(module, "revokeIdentity", 1, 1, a => RevokeIdentity(Identity(a[0])));
            Bind(module, "getStatus", 0, 0, a =>
            {
                PruneTickets();
                return Row(("enabled", DynValue.NewBoolean(admissionEnabled)), ("signed", DynValue.NewBoolean(signedAdmission != null)), ("cloudGate", DynValue.NewBoolean(cloudGateEnabled)), ("remaining", DynValue.NewNumber(tickets.Count + namedTickets.Count)), ("admitted", DynValue.NewNumber(admitted.Count)), ("identified", DynValue.NewNumber(identities.Count)));
            });
        }

        private DynValue ConfigureSigned(string key, string audience, int limit)
        {
            Idle(); RestoreAdmission();
            if (issuerAudiences.Count >= 256 || issuerAudiences.Contains(audience)) throw new InvalidOperationException("Use a new issuer audience for every deployment session.");
            var next = new SignedAdmissionTickets(key, audience);
            issuerAudiences.Add(audience);
            ClearSignedAdmission(); signedAdmission = next; signedRequired = true;
            tickets.Clear(); namedTickets.Clear(); identities.Clear();
            admissionEnabled = true; admissionLimit = limit; cloudGateEnabled = false; cloudTicket = null;
            return DynValue.True;
        }

        private static void ControlAdmissionKeys(Table options)
        {
            if (options.MetaTable != null || options.Pairs.Any(pair => pair.Key.Type != DataType.String || !new[] { "key", "audience", "maxClients" }.Contains(pair.Key.String)))
                throw new ArgumentException("Unexpected signed admission field.");
        }

        private void ClearSignedAdmission()
        {
            signedAdmission?.Dispose(); signedAdmission = null;
        }

        private static string Identity(DynValue value)
        {
            var subject = String(value);
            if (subject.Length > 128 || !System.Text.RegularExpressions.Regex.IsMatch(subject, @"\A[A-Za-z0-9_.:@-]+\z")) throw new ArgumentException("Invalid admission subject.");
            return subject;
        }

        private void PruneTickets()
        {
            foreach (var pair in namedTickets.Where(x => scheduler.RealTime >= x.Value.Expires).ToArray()) namedTickets.Remove(pair.Key);
        }
        private bool CloudMember(string subject) => cloudSession != null && cloudSession.Players.Any(player => player.Id == subject);
        private DynValue IssueTicket(string subject, float ttl)
        {
            if (signedRequired || requireSignedAdmission) throw new InvalidOperationException("Signed credentials must be issued by the external identity issuer.");
            if (cloudGateEnabled)
            {
                Server();
                if (!CloudOwnsNetwork || !CloudMember(subject) || subject == Unity.Services.Authentication.AuthenticationService.Instance.PlayerId)
                    throw new InvalidOperationException("Issue cloud tickets only to another current room member.");
            }
            else
            {
                if (!admissionEnabled) throw new InvalidOperationException("Configure direct admission first.");
                if (manager != null && manager.IsListening) Server(); else Idle();
            }
            PruneTickets();
            if (identities.ContainsValue(subject)) throw new InvalidOperationException("Subject already has a live admission.");
            foreach (var pair in namedTickets.Where(x => x.Value.Subject == subject).ToArray()) namedTickets.Remove(pair.Key);
            if (namedTickets.Count + tickets.Count >= 256) throw new InvalidOperationException("Ticket capacity exceeded.");
            var bytes = new byte[32]; using (var generator = RandomNumberGenerator.Create()) generator.GetBytes(bytes);
            var token = Convert.ToBase64String(bytes);
            namedTickets.Add(HashTicket(TicketBytes(token)), new AdmissionTicket(subject, scheduler.RealTime + ttl, cloudGateEnabled ? cloudSession.Id : null));
            return DynValue.NewString(token);
        }
        private bool HasAdmissionIdentity(ulong peer) => manager != null && manager.IsHost && peer == manager.LocalClientId || identities.ContainsKey(peer);
        private bool ConsumeNamedTicket(string hash, ulong peer, bool cloud)
        {
            PruneTickets();
            if (!namedTickets.TryGetValue(hash, out var ticket) || identities.ContainsKey(peer) || identities.ContainsValue(ticket.Subject)) return false;
            if (cloud ? cloudSession == null || ticket.Session != cloudSession.Id || !CloudMember(ticket.Subject) : ticket.Session != null) return false;
            namedTickets.Remove(hash); identities.Add(peer, ticket.Subject); admitted.Add(peer); return true;
        }
        private DynValue RevokeIdentity(string subject)
        {
            if (manager != null && manager.IsListening) Server(); else Idle();
            var changed = signedAdmission?.Revoke(subject) ?? false;
            changed |= recipeReservations.Remove(subject);
            foreach (var pair in namedTickets.Where(x => x.Value.Subject == subject).ToArray()) { namedTickets.Remove(pair.Key); changed = true; }
            foreach (var pair in identities.Where(x => x.Value == subject).ToArray())
            {
                identities.Remove(pair.Key); admitted.Remove(pair.Key);
                directDeadlines.Remove(pair.Key);
                DropWirePeer(pair.Key);
                manager.DisconnectClient(pair.Key); changed = true;
            }
            return DynValue.NewBoolean(changed);
        }
        private bool AcceptHello(ulong peer, DynValue payload)
        {
            if (!cloudGateEnabled) return payload.IsNil();
            if (!CloudOwnsNetwork || cloudSession == null) return false;
            if (identities.TryGetValue(peer, out var existing)) return CloudMember(existing);
            if (cloudDeadlines.TryGetValue(peer, out var deadline) && scheduler.RealTime >= deadline) return false;
            if (payload.Type != DataType.String || payload.String.Length < 24 || payload.String.Length > 128) return false;
            if (!ConsumeNamedTicket(HashTicket(TicketBytes(payload.String)), peer, true)) return false;
            cloudDeadlines.Remove(peer); return true;
        }
        private void PollCloudAdmission()
        {
            if (!cloudGateEnabled || cloudSession == null || manager == null || !manager.IsServer || wireScope == null) return;
            foreach (var peer in manager.ConnectedClientsIds.ToArray())
            {
                if (peer == NetworkManager.ServerClientId) continue;
                if (identities.TryGetValue(peer, out var subject))
                {
                    if (CloudMember(subject)) continue;
                    recipeReservations.Remove(subject);
                    identities.Remove(peer); admitted.Remove(peer); DropWirePeer(peer); manager.DisconnectClient(peer); continue;
                }
                if (!cloudDeadlines.TryGetValue(peer, out var deadline)) cloudDeadlines[peer] = scheduler.RealTime + cloudAdmissionTimeout;
                else if (scheduler.RealTime >= deadline) { cloudDeadlines.Remove(peer); manager.DisconnectClient(peer); }
            }
        }
        private void ClearAdmissionPeers()
        {
            admitted.Clear(); identities.Clear(); cloudDeadlines.Clear(); directDeadlines.Clear(); announcedCloudPeers.Clear(); cloudTicket = null;
            // Unused room-bound credentials cannot survive a transport session.
            foreach (var pair in namedTickets.Where(x => x.Value.Session != null).ToArray()) namedTickets.Remove(pair.Key);
        }
        private sealed class AdmissionTicket
        {
            internal readonly string Subject, Session;
            internal readonly double Expires;
            internal AdmissionTicket(string subject, double expires, string session) { Subject = subject; Expires = expires; Session = session; }
        }

        private static byte[] TicketBytes(string value)
        {
            if (value.Length < 24 || value.Length > 128 || value.Any(c => c < 33 || c > 126)) throw new ArgumentException("Ticket must contain 24–128 printable non-space ASCII characters.");
            return Encoding.ASCII.GetBytes(value);
        }

        private static string HashTicket(byte[] bytes)
        {
            using var hash = SHA256.Create();
            return Convert.ToBase64String(hash.ComputeHash(bytes));
        }

        private void PrepareAdmission(string mode, Table options)
        {
            RestoreAdmission();
            var token = options?.Get("ticket") ?? DynValue.Nil;
            if (mode != "client" && (signedRequired || requireSignedAdmission) && signedAdmission == null) throw new InvalidOperationException("Configure a fresh signed issuer audience before restarting.");
            if (mode == "client" && admissionEnabled) throw new InvalidOperationException("Admission configuration is server-side. Disable it before joining as a client.");
            if (mode != "client" && !token.IsNil()) throw new ArgumentException("Only clients send an admission ticket.");
            if (!admissionEnabled && token.IsNil()) return;
            if (mode != "client" && manager.NetworkConfig.PlayerPrefab != null) throw new InvalidOperationException("Ticket sessions use explicit server-controlled spawning, not an automatic player prefab.");
            if (manager.ConnectionApprovalCallback != null) throw new InvalidOperationException("An external connection approval callback is installed; Horizen will not replace it.");
            var payload = Array.Empty<byte>();
            if (!token.IsNil())
            {
                var value = String(token);
                if (SignedAdmissionTickets.IsSigned(value))
                {
                    if (!SignedAdmissionTickets.IsTransportToken(value)) throw new ArgumentException("Invalid signed credential format.");
                    payload = Encoding.ASCII.GetBytes(value);
                }
                else payload = TicketBytes(value);
            }
            previousApproval = manager.NetworkConfig.ConnectionApproval;
            previousConnectionData = manager.NetworkConfig.ConnectionData;
            admissionInstalled = true;
            manager.NetworkConfig.ConnectionApproval = true;
            manager.NetworkConfig.ConnectionData = payload;
            if (mode != "client") manager.ConnectionApprovalCallback = ApproveDirectConnection;
        }

        private void ApproveDirectConnection(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
        {
            response.Pending = false;
            response.Approved = false;
            response.CreatePlayerObject = false;
            response.Reason = "Admission denied.";
            if (request.ClientNetworkId == NetworkManager.ServerClientId)
            {
                response.Approved = true;
                response.Reason = string.Empty;
                return;
            }
            var payload = request.Payload;
            if (disposed || !admissionEnabled || (signedRequired || requireSignedAdmission) && signedAdmission == null || sceneChange != null || sceneFault || admitted.Count >= admissionLimit || payload == null || payload.Length < 24 || payload.Length > (signedAdmission == null ? 128 : SignedAdmissionTickets.MaximumLength) || payload.Any(c => c < 33 || c > 126)) return;
            // Consumed before synchronizing any native objects. Failed handshakes require a new ticket.
            if (signedAdmission != null)
            {
                if (!signedAdmission.TryConsume(Encoding.ASCII.GetString(payload), DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    candidate => !identities.ContainsKey(request.ClientNetworkId) && !identities.ContainsValue(candidate), out var subject)) return;
                identities.Add(request.ClientNetworkId, subject);
            }
            else
            {
                var hash = HashTicket(payload);
                if (!ConsumeNamedTicket(hash, request.ClientNetworkId, false) && (recipeDirect || !tickets.Remove(hash))) return;
            }
            admitted.Add(request.ClientNetworkId);
            if (recipeDirect || signedAdmission != null) directDeadlines[request.ClientNetworkId] = scheduler.RealTime + 20;
            response.Approved = true;
            response.Reason = string.Empty;
        }

        private void ClearClientConnectionCredential()
        {
            if (admissionInstalled && manager != null && !manager.IsServer)
            {
                var data = manager.NetworkConfig.ConnectionData;
                if (data != null && !ReferenceEquals(data, previousConnectionData)) Array.Clear(data, 0, data.Length);
                manager.NetworkConfig.ConnectionData = Array.Empty<byte>();
            }
        }

        private void RestoreAdmission()
        {
            if (!admissionInstalled || manager == null || manager.IsListening || manager.ShutdownInProgress) return;
            manager.ConnectionApprovalCallback -= ApproveDirectConnection;
            var currentData = manager.NetworkConfig.ConnectionData;
            if (currentData != null && !ReferenceEquals(currentData, previousConnectionData)) Array.Clear(currentData, 0, currentData.Length);
            manager.NetworkConfig.ConnectionApproval = previousApproval;
            manager.NetworkConfig.ConnectionData = previousConnectionData ?? Array.Empty<byte>();
            previousConnectionData = null;
            admissionInstalled = false;
            ClearAdmissionPeers();
        }
    }
}
