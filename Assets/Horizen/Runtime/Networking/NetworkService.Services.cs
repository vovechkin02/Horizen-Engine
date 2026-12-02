using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Core.Environments;
using Unity.Services.Multiplayer;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Networking
{
    /// <summary>Unity Gaming Services session lifecycle; the MPS SDK owns Relay and NGO startup.</summary>
    internal sealed partial class NetworkService
    {
        private static NetworkService cloudNetworkOwner;
        private static NetworkService cloudRequestOwner;
        private static string initializedEnvironment;
        private ISession cloudSession;
        private LuaOperation cloudOperation;
        private Task cloudDrain;
        private string lastSessionId;
        private string lastCloudState;
        private bool cloudConnecting;
        private CancellationTokenSource matchmakingCancellation;
        internal static bool CloudReserved => cloudNetworkOwner != null;
        private bool CloudBusy => cloudRequestOwner != null;
        private bool CloudOwnsNetwork => cloudNetworkOwner == this;

        private void RegisterServices(Table network)
        {
            var auth = new Table(script);
            var rooms = new Table(script);
            var matchmaking = new Table(script);
            network.Set("Auth", DynValue.NewTable(auth));
            network.Set("Rooms", DynValue.NewTable(rooms));
            network.Set("Sessions", DynValue.NewTable(rooms));
            network.Set("Matchmaking", DynValue.NewTable(matchmaking));
            Bind(network, "initialize", 0, 1, a => InitializeServices(Options(a)));
            Bind(auth, "getStatus", 0, 0, a => AuthStatus());
            Bind(auth, "signInAnonymously", 0, 0, a =>
            {
                RequireInitialized();
                return CloudRequest(async () =>
                {
                    if (!AuthenticationService.Instance.IsAuthorized) await AuthenticationService.Instance.SignInAnonymouslyAsync();
                    return true;
                }, _ => AuthStatus());
            });
            Bind(auth, "signOut", 0, 0, a =>
            {
                RequireInitialized();
                if (CloudReserved || CloudBusy || NetworkAuthority.SessionActive) throw new InvalidOperationException("Stop networking before signing out.");
                if (MultiplayerService.Instance.Sessions.Count != 0) throw new InvalidOperationException("Leave all active SDK sessions before signing out.");
                AuthenticationService.Instance.SignOut();
                return AuthStatus();
            });
            Bind(rooms, "getCurrent", 0, 0, a => cloudSession == null ? DynValue.Nil : SessionSnapshot(cloudSession));
            Bind(rooms, "getLastSessionId", 0, 0, a => TextOrNil(lastSessionId));
            Bind(rooms, "create", 1, 1, a =>
            {
                var options = CreateOptions(Table(a[0]));
                return ConnectCloud(async () => await MultiplayerService.Instance.CreateSessionAsync(options));
            });
            Bind(rooms, "createOrJoin", 2, 2, a =>
            {
                var id = String(a[0]); var options = CreateOptions(Table(a[1]));
                return ConnectCloud(() => MultiplayerService.Instance.CreateOrJoinSessionAsync(id, options));
            });
            Bind(rooms, "join", 1, 2, a => JoinCloud(String(a[0]), a.Count == 2 ? Table(a[1]) : null, false));
            Bind(rooms, "joinByCode", 1, 2, a => JoinCloud(String(a[0]), a.Count == 2 ? Table(a[1]) : null, true));
            Bind(rooms, "reconnect", 1, 1, a =>
            {
                var id = String(a[0]);
                return ReconnectCloud(id);
            });
            Bind(rooms, "getJoinedIds", 0, 0, a =>
            {
                RequireSignedIn();
                return CloudRequest(() => MultiplayerService.Instance.GetJoinedSessionIdsAsync(), ids => List(ids.Select(DynValue.NewString)));
            });
            Bind(rooms, "find", 0, 1, a => FindRooms(Options(a)));
            Bind(rooms, "leave", 0, 0, a => LeaveCloud());
            Bind(rooms, "delete", 0, 0, a => { CurrentHost(); return LeaveCloud(true); });
            Bind(rooms, "refresh", 0, 0, a =>
            {
                var session = CurrentSession();
                return CloudRequest(async () => { await session.RefreshAsync(); return session; }, SessionSnapshot);
            });
            Bind(rooms, "getPlayers", 0, 0, a => PlayerSnapshots(CurrentSession()));
            Bind(rooms, "setProperty", 2, 3, a =>
            {
                var host = CurrentHost(); var key = PropertyKey(a[0]);
                var visibility = key == "gameMode" ? VisibilityPropertyOptions.Public : Visibility(a.Count == 3 ? a[2] : DynValue.Nil);
                var value = a[1].IsNil() ? null : PropertyValue(a[1]);
                if (key == "gameMode" && value != null && System.Text.Encoding.UTF8.GetByteCount(value) > 128) throw new ArgumentException("Indexed gameMode exceeds 128 bytes.");
                var property = value == null ? null : new SessionProperty(value, visibility, key == "gameMode" ? PropertyIndex.String1 : PropertyIndex.None);
                return CloudRequest(async () => { host.SetProperty(key, property); await host.SavePropertiesAsync(); return true; }, _ => SessionSnapshot(host));
            });
            Bind(rooms, "update", 1, 1, a => UpdateRoom(Table(a[0])));
            Bind(rooms, "setPlayerProperty", 2, 3, a =>
            {
                var session = CurrentSession(); var key = PropertyKey(a[0]);
                var property = a[1].IsNil() ? null : new PlayerProperty(PropertyValue(a[1]), Visibility(a.Count == 3 ? a[2] : DynValue.Nil));
                return CloudRequest(async () =>
                {
                    session.CurrentPlayer.SetProperty(key, property);
                    await session.SaveCurrentPlayerDataAsync(); return true;
                }, _ => SessionSnapshot(session));
            });
            Bind(rooms, "kick", 1, 1, a =>
            {
                var host = CurrentHost(); var id = String(a[0]);
                if (id == AuthenticationService.Instance.PlayerId || !host.Players.Any(p => p.Id == id)) throw new ArgumentException("Expected another current session member.");
                return CloudRequest(async () => { await host.RemovePlayerAsync(id); return true; }, _ => DynValue.True);
            });
            Bind(rooms, "quickJoin", 1, 1, a => QuickJoin(Table(a[0])));
            Bind(matchmaking, "quickJoin", 1, 1, a => QuickJoin(Table(a[0])));
            Bind(matchmaking, "search", 1, 1, a => Matchmake(Table(a[0])));
            Bind(matchmaking, "cancel", 0, 0, a =>
            {
                if (matchmakingCancellation == null || cloudOperation == null) return DynValue.False;
                cloudOperation.Dispose(); return DynValue.True;
            });
        }

        private static DynValue TextOrNil(string value) => string.IsNullOrEmpty(value) ? DynValue.Nil : DynValue.NewString(value);
        private static string OptionalText(Table options, string key, string fallback = null) => options == null || options.Get(key).IsNil() ? fallback : String(options.Get(key));
        private static bool OptionalFlag(Table options, string key, bool fallback = false) => options == null || options.Get(key).IsNil() ? fallback : Boolean(options.Get(key));
        private static int OptionalInt(Table options, string key, int fallback, int min, int max) => options == null || options.Get(key).IsNil() ? fallback : Gameplay.StageNineValues.Integer(options.Get(key), min, max);
        private static string PropertyKey(DynValue value)
        {
            var key = String(value);
            if (key.Length > 64) throw new ArgumentException("Property keys must not exceed 64 characters.");
            return key;
        }
        private static string PropertyValue(DynValue value)
        {
            if (value.Type != DataType.String || System.Text.Encoding.UTF8.GetByteCount(value.String) > 512) throw new ArgumentException("Property values must be strings of at most 512 UTF-8 bytes.");
            return value.String;
        }
        private static VisibilityPropertyOptions Visibility(DynValue value)
        {
            if (value.IsNil()) return VisibilityPropertyOptions.Member;
            return String(value) switch
            {
                "public" => VisibilityPropertyOptions.Public,
                "member" => VisibilityPropertyOptions.Member,
                "private" => VisibilityPropertyOptions.Private,
                _ => throw new ArgumentException("Visibility must be public, member or private.")
            };
        }

        private void RequireInitialized()
        {
            if (disposed || !Application.isPlaying || UnityServices.State != ServicesInitializationState.Initialized) throw new InvalidOperationException("Initialize Unity Gaming Services in Play Mode first.");
        }
        private void RequireSignedIn()
        {
            RequireInitialized();
            if (!AuthenticationService.Instance.IsAuthorized) throw new InvalidOperationException("Sign in to Unity Authentication first.");
        }
        private DynValue AuthStatus()
        {
            var t = new Table(script);
            var initialized = UnityServices.State == ServicesInitializationState.Initialized;
            t.Set("initialized", DynValue.NewBoolean(initialized));
            t.Set("signedIn", DynValue.NewBoolean(initialized && AuthenticationService.Instance.IsSignedIn));
            t.Set("authorized", DynValue.NewBoolean(initialized && AuthenticationService.Instance.IsAuthorized));
            t.Set("playerId", initialized && AuthenticationService.Instance.IsSignedIn ? TextOrNil(AuthenticationService.Instance.PlayerId) : DynValue.Nil);
            t.Set("environment", TextOrNil(initializedEnvironment));
            return DynValue.NewTable(t);
        }
        private DynValue InitializeServices(Table options)
        {
            if (!Application.isPlaying) throw new InvalidOperationException("Unity Gaming Services requires Play Mode.");
            var environment = OptionalText(options, "environment");
            var profile = OptionalText(options, "profile");
            if (profile != null && (profile.Length > 30 || !profile.All(c => (c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9') || c == '-' || c == '_'))) throw new ArgumentException("Invalid authentication profile.");
            if (UnityServices.State == ServicesInitializationState.Initialized && (environment != null && environment != initializedEnvironment || profile != null)) throw new InvalidOperationException("UGS is already initialized. Select environment and profile before initialization.");
            return CloudRequest(async () =>
            {
                if (UnityServices.State != ServicesInitializationState.Initialized)
                {
                    var initialization = new InitializationOptions();
                    if (environment != null) initialization.SetEnvironmentName(environment);
                    if (profile != null) initialization.SetProfile(profile);
                    await UnityServices.InitializeAsync(initialization);
                    initializedEnvironment = environment;
                }
                return true;
            }, _ => AuthStatus());
        }

        private SessionOptions CreateOptions(Table options)
        {
            var maxPlayers = OptionalInt(options, "maxPlayers", 4, 2, 100);
            var name = OptionalText(options, "name", "Horizen Game");
            var password = OptionalText(options, "password");
            if (name.Length > 64 || password != null && (password.Length < 8 || password.Length > 64)) throw new ArgumentException("Invalid session name or password length (8–64 characters).");
            if (OptionalText(options, "transport", "relay") != "relay") throw new ArgumentException("Cloud sessions use Relay. Use the direct NGO API for direct connections.");
            var properties = new Dictionary<string, SessionProperty>(StringComparer.Ordinal);
            var data = options.Get("properties");
            if (!data.IsNil())
            {
                foreach (var pair in Table(data).Pairs)
                {
                    if (properties.Count >= 15) throw new ArgumentException("Too many custom session properties.");
                    properties.Add(PropertyKey(pair.Key), new SessionProperty(PropertyValue(pair.Value), VisibilityPropertyOptions.Public));
                }
            }
            // Indexed game-mode property is reserved for discovery and quick join.
            var mode = OptionalText(options, "gameMode");
            if (mode != null)
            {
                if (System.Text.Encoding.UTF8.GetByteCount(mode) > 128 || properties.ContainsKey("gameMode")) throw new ArgumentException("Invalid or duplicate indexed gameMode.");
                properties.Add("gameMode", new SessionProperty(mode, VisibilityPropertyOptions.Public, PropertyIndex.String1));
            }
            var result = new SessionOptions { Name = name, MaxPlayers = maxPlayers, IsPrivate = OptionalFlag(options, "private"), IsLocked = OptionalFlag(options, "locked"), Password = password, SessionProperties = properties };
            return result.WithRelayNetwork(OptionalText(options, "region"));
        }
        private DynValue JoinCloud(string id, Table options, bool byCode)
        {
            var join = new JoinSessionOptions { Password = OptionalText(options, "password") };
            return ConnectCloud(() => byCode ? MultiplayerService.Instance.JoinSessionByCodeAsync(id, join) : MultiplayerService.Instance.JoinSessionByIdAsync(id, join));
        }
        private static List<FilterOption> Filters(Table options)
        {
            var filters = new List<FilterOption> { new FilterOption(FilterField.AvailableSlots, "1", FilterOperation.GreaterOrEqual) };
            var mode = OptionalText(options, "gameMode");
            if (mode != null) filters.Add(new FilterOption(FilterField.StringIndex1, mode, FilterOperation.Equal));
            return filters;
        }
        private DynValue FindRooms(Table options)
        {
            RequireSignedIn();
            var query = new QuerySessionsOptions { Count = OptionalInt(options, "count", 20, 1, 100), Skip = OptionalInt(options, "skip", 0, 0, 10000), FilterOptions = Filters(options) };
            return CloudRequest(() => MultiplayerService.Instance.QuerySessionsAsync(query), result => List(result.Sessions.Select(RoomInfo)));
        }
        private DynValue QuickJoin(Table options)
        {
            var session = CreateOptions(options);
            var quick = new QuickJoinOptions { Filters = Filters(options), Timeout = TimeSpan.FromSeconds(OptionalInt(options, "searchTimeout", 5, 1, 30)), CreateSession = OptionalFlag(options, "createIfMissing") };
            return ConnectCloud(() => MultiplayerService.Instance.MatchmakeSessionAsync(quick, session));
        }
        private DynValue Matchmake(Table options)
        {
            var queue = String(options.Get("queue"));
            var attributes = new Dictionary<string, object>(StringComparer.Ordinal);
            var data = options.Get("attributes");
            if (!data.IsNil()) foreach (var pair in Table(data).Pairs)
            {
                if (attributes.Count >= 16) throw new ArgumentException("Too many ticket attributes.");
                object value;
                switch (pair.Value.Type)
                {
                    case DataType.String: value = PropertyValue(pair.Value); break;
                    case DataType.Boolean: value = pair.Value.Boolean; break;
                    case DataType.Number: value = Number(pair.Value); break;
                    default: throw new ArgumentException("Matchmaker attributes must be scalar strings, numbers or booleans.");
                }
                attributes.Add(PropertyKey(pair.Key), value);
            }
            var match = new MatchmakerOptions { QueueName = queue, TicketAttributes = attributes };
            var session = CreateOptions(options);
            var cancellation = new CancellationTokenSource();
            try
            {
                var result = ConnectCloud(() => MultiplayerService.Instance.MatchmakeSessionAsync(match, session, cancellation.Token), cancellation);
                matchmakingCancellation = cancellation;
                return result;
            }
            catch { cancellation.Dispose(); throw; }
        }
        private ISession CurrentSession()
        {
            RequireSignedIn();
            if (cloudSession == null) throw new InvalidOperationException("No active Unity session.");
            return cloudSession;
        }
        private IHostSession CurrentHost()
        {
            var session = CurrentSession();
            if (!session.IsHost) throw new InvalidOperationException("Session host authority is required.");
            return session.AsHost();
        }
        private DynValue UpdateRoom(Table options)
        {
            var host = CurrentHost();
            var name = OptionalText(options, "name");
            if (name != null && name.Length > 64) throw new ArgumentException("Session name is too long.");
            var isPrivate = OptionalFlag(options, "private", host.IsPrivate);
            var locked = OptionalFlag(options, "locked", host.IsLocked);
            if (OptionalInt(options, "maxPlayers", host.MaxPlayers, 2, 100) != host.MaxPlayers) throw new ArgumentException("Relay session capacity is fixed at creation.");
            return CloudRequest(async () =>
            {
                if (name != null) host.Name = name;
                host.IsPrivate = isPrivate; host.IsLocked = locked;
                await host.SavePropertiesAsync(); return true;
            }, _ => SessionSnapshot(host));
        }
        private DynValue RoomInfo(ISessionInfo info)
        {
            var t = new Table(script);
            t.Set("id", TextOrNil(info.Id)); t.Set("name", TextOrNil(info.Name));
            t.Set("maxPlayers", DynValue.NewNumber(info.MaxPlayers));
            t.Set("availableSlots", DynValue.NewNumber(info.AvailableSlots));
            t.Set("locked", DynValue.NewBoolean(info.IsLocked)); t.Set("hasPassword", DynValue.NewBoolean(info.HasPassword));
            t.Set("properties", Properties(info.Properties)); return DynValue.NewTable(t);
        }
        private DynValue Properties(IReadOnlyDictionary<string, SessionProperty> properties)
        {
            var t = new Table(script);
            if (properties != null) foreach (var pair in properties) if (pair.Value != null) t.Set(pair.Key, pair.Value.Value == null ? DynValue.Nil : DynValue.NewString(pair.Value.Value));
            return DynValue.NewTable(t);
        }
        private DynValue PlayerSnapshots(ISession session)
        {
            return List(session.Players.Select(player =>
            {
                var t = new Table(script); var props = new Table(script);
                t.Set("id", TextOrNil(player.Id));
                if (player.Properties != null) foreach (var pair in player.Properties) if (pair.Value != null) props.Set(pair.Key, pair.Value.Value == null ? DynValue.Nil : DynValue.NewString(pair.Value.Value));
                t.Set("properties", DynValue.NewTable(props)); return DynValue.NewTable(t);
            }));
        }
        private DynValue SessionSnapshot(ISession session)
        {
            var t = new Table(script);
            t.Set("id", TextOrNil(session.Id)); t.Set("joinCode", TextOrNil(session.Code)); t.Set("name", TextOrNil(session.Name));
            t.Set("maxPlayers", DynValue.NewNumber(session.MaxPlayers)); t.Set("playerCount", DynValue.NewNumber(session.Players.Count));
            t.Set("isHost", DynValue.NewBoolean(session.IsHost)); t.Set("hostId", TextOrNil(session.Host));
            t.Set("private", DynValue.NewBoolean(session.IsPrivate)); t.Set("locked", DynValue.NewBoolean(session.IsLocked));
            t.Set("connected", DynValue.NewBoolean(manager != null && manager.IsListening && manager.IsConnectedClient));
            t.Set("state", DynValue.NewString(session.State.ToString()));
            t.Set("properties", Properties(session.Properties)); t.Set("players", PlayerSnapshots(session));
            return DynValue.NewTable(t);
        }
    }
}
