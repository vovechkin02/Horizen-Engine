using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Entities;
using Horizen.Characters;
using Horizen.Gameplay.Behaviors.Tasks;
using Horizen.Lifetimes;
using Horizen.Networking;
using Horizen.Networking.Characters;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Traits;
using Unity.Netcode;
using UnityEngine;
using NativeEvents = Opsive.Shared.Events.EventHandler;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay.Behaviors.Tactics
{
    /// <summary>Owns a game-local or server-owned match roster, score, spawn selection and tactical state.</summary>
    internal sealed partial class TacticalMatch : IDisposable
    {
        private readonly Script script;
        private readonly EntityService entities;
        private readonly NetworkService network;
        private readonly CharacterService characters;
        private readonly Func<CallbackArguments, int, ResourceScope> scope;
        private readonly Dictionary<GameObject, Member> members = new Dictionary<GameObject, Member>();
        private readonly Dictionary<string, int> scores = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<EntityRecord, string> resources = new Dictionary<EntityRecord, string>();
        private readonly List<(EntityRecord Entity, string Team)> spawns = new List<(EntityRecord, string)>();
        private readonly List<(GameObject Source, Vector3 Position, float Radius, float Expires)> noises = new List<(GameObject, Vector3, float, float)>();
        private readonly Dictionary<(GameObject Leader, string Group), List<GameObject>> queues = new Dictionary<(GameObject, string), List<GameObject>>();
        private readonly Dictionary<GameObject, Vector3> covers = new Dictionary<GameObject, Vector3>();
        private readonly Dictionary<(string Team, GameObject Target), (Vector3 Position, float Observed, float Expires)> memories = new Dictionary<(string, GameObject), (Vector3, float, float)>();
        private ResourceScope owner;
        private ResourceScope server;
        private ResourceScope.Registration registration;
        private float duration, end, respawnDelay;
        private int limit;
        private string state = "idle", winner = string.Empty;
        private bool disposed;

        internal TacticalMatch(Script script, EntityService entities, CharacterService characters, NetworkService network, Func<CallbackArguments, int, ResourceScope> scope)
        {
            this.script = script;
            this.entities = entities;
            this.network = network;
            this.characters = characters;
            this.scope = scope;
        }

        private bool Authority => !disposed && (NetworkAuthority.SessionActive ? server != null && !server.IsDisposed && network.TacticalServerScope == server : server == null);
        private void RequireMatch()
        {
            if (owner == null || owner.IsDisposed || !Authority) throw new ScriptRuntimeException("Configure an authoritative Deathmatch first.");
        }
        private static float Range(DynValue value, float min, float max)
        {
            var number = Number(value);
            if (number < min || number > max) throw new ScriptRuntimeException("Tactical value is outside its bounds.");
            return number;
        }
        private bool CanMutate(GameObject actor)
        {
            if (!Authority || actor == null) return false;
            if (!NetworkAuthority.SessionActive) return !NetworkAuthority.IsNetworked(actor);
            return network.ResolveBehaviorActor(actor) != null;
        }

        internal void Register()
        {
            var module = new Table(script);
            script.Globals.Set("Deathmatch", DynValue.NewTable(module));
            Bind(module, "configure", 1, 2, args =>
            {
                if (owner != null) throw new ScriptRuntimeException("Close the current match before configuring another.");
                var options = Table(args[0]);
                BehaviorCompiler.Keys(options, "duration", "scoreLimit", "respawnDelay");
                var seconds = Range(options.Get("duration"), 1, 86400);
                var maximum = BehaviorValues.Integer(options.Get("scoreLimit"), 1, 100000);
                var delay = options.Get("respawnDelay").IsNil() ? -1 : Range(options.Get("respawnDelay"), -1, 600);
                server = network.TacticalServerScope;
                if (!Authority) { server = null; throw new ScriptRuntimeException("Only the active server or offline game may configure a match."); }
                var nextOwner = scope(args, 1);
                try { registration = nextOwner.Track(new MatchLifetime(this)); }
                catch { server = null; throw; }
                owner = nextOwner; duration = seconds; limit = maximum; respawnDelay = delay; state = "configured";
                return DynValue.True;
            });
            Bind(module, "join", 2, 2, args =>
            {
                RequireMatch();
                var entity = entities.Resolve(args[0]);
                var team = String(args[1]);
                if (string.IsNullOrWhiteSpace(team) || team.Length > 64 || members.Count >= 128 || members.ContainsKey(entity.Object) || !CanMutate(entity.Object) || entity.Object.GetComponent<Health>() == null)
                    throw new ScriptRuntimeException("Expected a unique authoritative character with native Health.");
                if (!scores.ContainsKey(team) && scores.Count >= 32) throw new ScriptRuntimeException("Team limit exceeded.");
                var member = new Member(this, entity, team) { Dead = !entity.Object.GetComponent<Health>().IsAlive(), RespawnAt = float.PositiveInfinity };
                try
                {
                    member.Registration = entity.Scope.Track(member);
                    NativeEvents.RegisterEvent<Vector3, Vector3, GameObject>(entity.Object, "OnDeath", member.OnDeath);
                    member.Subscribed = true;
                    members.Add(entity.Object, member);
                    if (!scores.ContainsKey(team)) scores.Add(team, 0);
                }
                catch { member.Dispose(); throw; }
                return DynValue.True;
            });
            Bind(module, "leave", 1, 1, args =>
            {
                RequireMatch();
                if (!members.TryGetValue(entities.Resolve(args[0]).Object, out var member)) return DynValue.False;
                member.Dispose(); return DynValue.True;
            });
            Bind(module, "addSpawn", 2, 2, args =>
            {
                RequireMatch();
                var marker = entities.Resolve(args[0]); var team = String(args[1]);
                if (spawns.Count >= 128 || spawns.Any(s => s.Entity == marker)) throw new ScriptRuntimeException("Duplicate spawn or spawn limit exceeded.");
                spawns.Add((marker, team)); return DynValue.True;
            });
            Bind(module, "registerResource", 2, 2, args =>
            {
                RequireMatch();
                var entity = entities.Resolve(args[0]); var kind = String(args[1]);
                if (kind.Length > 64 || resources.Count >= 256 && !resources.ContainsKey(entity)) throw new ScriptRuntimeException("Resource limit exceeded.");
                resources[entity] = kind; return DynValue.True;
            });
            Bind(module, "unregisterResource", 1, 1, args => { RequireMatch(); return DynValue.NewBoolean(resources.Remove(entities.Resolve(args[0]))); });
            Bind(module, "getResources", 1, 1, args => List(Resources(String(args[0]))));
            Bind(module, "start", 0, 0, args =>
            {
                RequireMatch();
                if (state != "configured" || members.Count < 2 || members.Values.Select(member => member.Team).Distinct().Count() < 2) throw new ScriptRuntimeException("A configured match needs at least two participants on two teams.");
                end = Time.unscaledTime + duration; state = "running"; Emit("started", DynValue.Nil); return DynValue.True;
            });
            Bind(module, "stop", 0, 0, args => { RequireMatch(); if (state == "running") Finish(); return DynValue.True; });
            Bind(module, "close", 0, 0, args => { RequireMatch(); Reset(); return DynValue.Nil; });
            Bind(module, "getStatus", 0, 0, args => Snapshot());
            Bind(module, "getPublicStatus", 0, 0, args => PublicStatus());
            Bind(module, "bindScoreboard", 1, 1, args => BindScoreboard(args[0]));
            Bind(module, "checkpoint", 1, 1, args => Checkpoint(args[0]));
            Bind(module, "restoreCheckpoint", 2, 2, args => RestoreMatch(args[0], args[1]));
            Bind(module, "getEnemies", 1, 1, args => List(Enemies(entities.Resolve(args[0]).Object)));
            Bind(module, "getTeammates", 1, 1, args => List(Teammates(entities.Resolve(args[0]).Object)));
            Bind(module, "getLastKnownPosition", 2, 2, args => Recall(entities.Resolve(args[0]).Object, entities.Resolve(args[1]).Object, out var point) ? Vector(script, point) : DynValue.Nil);
            Bind(module, "emitNoise", 3, 3, args =>
            {
                var actor = entities.Resolve(args[0]).Object;
                if (!Authority || !CanMutate(actor)) throw new ScriptRuntimeException("Noise requires authoritative source.");
                return DynValue.NewBoolean(Noise(actor, Range(args[1], 0.1f, 1000), Range(args[2], 0.01f, 30)));
            });
        }

        private DynValue List(IEnumerable<GameObject> actors)
        {
            var result = new Table(script); var index = 0;
            foreach (var actor in actors) if (entities.TryGetRegistered(actor, out var record)) result.Set(++index, record.Handle);
            return DynValue.NewTable(result);
        }
        private DynValue Snapshot()
        {
            var result = new Table(script); var teams = new Table(script); var players = new Table(script); var index = 0;
            result.Set("state", DynValue.NewString(state)); result.Set("winner", DynValue.NewString(winner));
            result.Set("remaining", DynValue.NewNumber(state == "running" ? Mathf.Max(0, end - Time.unscaledTime) : 0));
            foreach (var pair in scores) teams.Set(pair.Key, DynValue.NewNumber(pair.Value));
            foreach (var member in members.Values)
            {
                if (!member.Entity.Alive) continue;
                var player = new Table(script); player.Set("entity", member.Entity.Handle); player.Set("team", DynValue.NewString(member.Team));
                player.Set("kills", DynValue.NewNumber(member.Kills)); player.Set("deaths", DynValue.NewNumber(member.Deaths));
                players.Set(++index, DynValue.NewTable(player));
            }
            result.Set("scores", DynValue.NewTable(teams)); result.Set("players", DynValue.NewTable(players)); return DynValue.NewTable(result);
        }
        private void Emit(string name, DynValue value)
        {
            // A full script event queue must not interrupt the native death callback or score update.
            try { entities.Events.Emit("global:deathmatch." + name, value); }
            catch (Exception ex) { Debug.LogWarning("Horizen match event dropped: " + ex.Message); }
        }
        internal bool SameTeam(GameObject a, GameObject b) => a != null && b != null && members.TryGetValue(a, out var first) && members.TryGetValue(b, out var second) && first.Team == second.Team;
        internal bool HasMember(GameObject actor) => actor != null && members.ContainsKey(actor);
        internal List<GameObject> Enemies(GameObject actor) => HasMember(actor) ? members.Keys.Where(other => other != actor && !SameTeam(actor, other) && TacticalPerception.Living(other)).Take(128).ToList() : new List<GameObject>();
        internal List<GameObject> Teammates(GameObject actor) => HasMember(actor) ? members.Keys.Where(other => other != actor && SameTeam(actor, other) && TacticalPerception.Living(other)).Take(128).ToList() : new List<GameObject>();
        internal List<GameObject> Discover(GameObject actor, int mask, string tag, bool enemies)
        {
            var result = new List<GameObject>();
            if (enemies && HasMember(actor)) return Enemies(actor).Where(candidate => Matches(candidate, mask, tag)).ToList();
            foreach (var candidate in entities.RegisteredObjects())
            {
                if (candidate == actor || candidate == null || candidate.GetComponent<NetworkRecipeProxy>() != null || !TacticalPerception.Living(candidate) || !Matches(candidate, mask, tag) || enemies && SameTeam(actor, candidate)) continue;
                result.Add(candidate);
            }
            return result.OrderBy(candidate => (candidate.transform.position - actor.transform.position).sqrMagnitude).Take(128).ToList();
        }
        internal static bool Matches(GameObject actor, int mask, string tag) => (mask & (1 << actor.layer)) != 0 && (string.IsNullOrEmpty(tag) || actor.CompareTag(tag));
        internal List<GameObject> Resources(string kind) => resources.Where(pair => pair.Key.Alive && pair.Value == kind && pair.Key.Object.activeInHierarchy).Select(pair => pair.Key.Object).Take(128).ToList();

        internal bool CollectResource(GameObject actor, GameObject target, float radius)
        {
            if (actor == null || target == null || radius <= 0 || radius > 20) return false;
            if (NetworkAuthority.SessionActive) return network.CollectTacticalLoot(actor, target, radius);
            var character = characters.FindNative(actor);
            return character != null && character.Controller != "player" && character.Inventory != null && character.Inventory.CollectTacticalPickup(target, radius);
        }

        internal bool Noise(GameObject actor, float radius, float duration)
        {
            if (!Authority || !CanMutate(actor) || noises.Count >= 128 || !(radius > 0 && radius <= 1000) || !(duration > 0 && duration <= 30)) return false;
            noises.Add((actor, actor.transform.position, radius, Time.unscaledTime + duration)); return true;
        }
        internal bool Heard(GameObject listener, GameObject source, float radius, float threshold, int mask, bool occlusion) => TryHear(listener, source, radius, threshold, mask, occlusion, out _);

        /// <summary>Returns the recorded origin of an audible event, not the emitter's current position.</summary>
        internal bool TryHear(GameObject listener, GameObject source, float radius, float threshold, int mask, bool occlusion, out Vector3 position)
        {
            position = default;
            if (!Authority || !TacticalPerception.Living(listener) || !TacticalPerception.Living(source) || listener == source || !(radius > 0 && radius <= 1000) || !(threshold >= 0 && threshold <= 1)) return false;
            for (var i = noises.Count - 1; i >= 0; i--)
            {
                var noise = noises[i];
                if (noise.Source != source || noise.Expires < Time.unscaledTime) continue;
                var distance = Vector3.Distance(listener.transform.position, noise.Position);
                if (distance <= Mathf.Min(radius, noise.Radius) && 1 - distance / noise.Radius >= threshold && (!occlusion || TacticalPerception.ClearLine(listener, source, listener.transform.position, noise.Position, mask)))
                {
                    position = noise.Position;
                    return true;
                }
            }
            return false;
        }

        internal void Remember(GameObject actor, GameObject target, float seconds)
        {
            if (target != null) Remember(actor, target, target.transform.position, seconds);
        }

        internal void Remember(GameObject actor, GameObject target, Vector3 position, float seconds)
        {
            if (!Authority || !HasMember(actor) || !TacticalPerception.Living(target) || target == actor || SameTeam(actor, target) || !(seconds > 0 && seconds <= 60) || float.IsNaN(position.sqrMagnitude) || float.IsInfinity(position.sqrMagnitude)) return;
            var key = (members[actor].Team, target);
            if (!memories.ContainsKey(key))
            {
                var team = memories.Where(pair => pair.Key.Team == key.Item1).OrderBy(pair => pair.Value.Observed).ToArray();
                if (team.Length >= 16) memories.Remove(team[0].Key);
                else if (memories.Count >= 128) memories.Remove(memories.OrderBy(pair => pair.Value.Observed).First().Key);
            }
            memories[key] = (position, Time.unscaledTime, Time.unscaledTime + seconds);
        }

        internal bool Recall(GameObject actor, out GameObject target, out Vector3 position)
        {
            target = null; position = default;
            if (!Authority || !HasMember(actor)) return false;
            var team = members[actor].Team;
            var latest = float.NegativeInfinity;
            foreach (var pair in memories)
            {
                if (pair.Key.Team != team || !TacticalPerception.Living(pair.Key.Target) || SameTeam(actor, pair.Key.Target) || pair.Value.Expires < Time.unscaledTime || pair.Value.Observed <= latest) continue;
                target = pair.Key.Target; position = pair.Value.Position; latest = pair.Value.Observed;
            }
            return target != null;
        }

        internal bool Recall(GameObject actor, GameObject target, out Vector3 position)
        {
            position = default;
            if (!Authority || !HasMember(actor) || !TacticalPerception.Living(target) || SameTeam(actor, target) || !memories.TryGetValue((members[actor].Team, target), out var memory) || memory.Expires < Time.unscaledTime) return false;
            position = memory.Position;
            return true;
        }

        internal int JoinQueue(GameObject actor, GameObject leader, string group = "queue")
        {
            if (actor == null || leader == null || actor == leader || HasMember(actor) && !SameTeam(actor, leader)) return -1;
            var key = (leader, group);
            if (!queues.TryGetValue(key, out var queue)) { if (queues.Count >= 128) return -1; queues.Add(key, queue = new List<GameObject>()); }
            queue.RemoveAll(value => !TacticalPerception.Living(value));
            if (!queue.Contains(actor)) { if (queue.Count >= 128) return -1; queue.Add(actor); }
            return queue.IndexOf(actor) + 1;
        }
        internal void LeaveQueue(GameObject actor, GameObject leader, string group = "queue")
        {
            var key = (leader, group);
            if (!ReferenceEquals(leader, null) && queues.TryGetValue(key, out var queue)) { queue.Remove(actor); if (queue.Count == 0) queues.Remove(key); }
        }
        internal bool CoverAvailable(GameObject actor, Vector3 position, float spacing)
        {
            foreach (var pair in covers) if (pair.Key != actor && TacticalPerception.Living(pair.Key) && (pair.Value - position).sqrMagnitude < spacing * spacing) return false;
            return true;
        }
        internal bool ReserveCover(GameObject actor, Vector3 position, float spacing)
        {
            if (!CoverAvailable(actor, position, spacing) || !covers.ContainsKey(actor) && covers.Count >= 256) return false;
            covers[actor] = position; return true;
        }
        internal void ReleaseCover(GameObject actor) { if (!ReferenceEquals(actor, null)) covers.Remove(actor); }

        private void Death(Member victim, GameObject attacker)
        {
            if (state != "running" || !Authority || victim.Dead || !victim.Entity.Alive || !CanMutate(victim.Entity.Object)) return;
            victim.Dead = true; victim.Deaths++; victim.RespawnAt = respawnDelay < 0 ? float.PositiveInfinity : Time.unscaledTime + respawnDelay;
            var killerRoot = attacker == null ? null : attacker.GetComponentInParent<Health>();
            if (killerRoot != null && members.TryGetValue(killerRoot.gameObject, out var killer) && killer != victim && killer.Team != victim.Team)
            {
                killer.Kills++; scores[killer.Team]++;
            }
            Emit("scoreChanged", Snapshot());
            if (scores.Values.Any(score => score >= limit)) Finish();
        }
        private void Finish()
        {
            state = "finished";
            var ranked = scores.OrderByDescending(pair => pair.Value).ToArray();
            winner = ranked.Length > 0 && (ranked.Length == 1 || ranked[0].Value > ranked[1].Value) ? ranked[0].Key : string.Empty;
            Emit("finished", Snapshot());
        }
        internal void Poll()
        {
            if (owner != null && (!Authority || owner.IsDisposed)) Reset();
            noises.RemoveAll(noise => noise.Source == null || noise.Expires < Time.unscaledTime);
            foreach (var key in memories.Where(pair => !TacticalPerception.Living(pair.Key.Target) || pair.Value.Expires < Time.unscaledTime).Select(pair => pair.Key).ToArray()) memories.Remove(key);
            foreach (var actor in covers.Keys.Where(value => !TacticalPerception.Living(value)).ToArray()) covers.Remove(actor);
            foreach (var leader in queues.Keys.ToArray()) { queues[leader].RemoveAll(value => !TacticalPerception.Living(value)); if (!TacticalPerception.Living(leader.Leader) || queues[leader].Count == 0) queues.Remove(leader); }
            foreach (var item in resources.Keys.Where(record => !record.Alive).ToArray()) resources.Remove(item);
            foreach (var member in members.Values.ToArray()) if (!member.Entity.Alive || !CanMutate(member.Entity.Object)) member.Dispose();
            PollScoreboard();
            if (state != "running") return;
            if (Time.unscaledTime >= end) { Finish(); return; }
            foreach (var member in members.Values.ToArray())
            {
                if (!member.Entity.Alive || !CanMutate(member.Entity.Object)) { member.Dispose(); continue; }
                var actor = member.Entity.Object; var health = actor.GetComponent<Health>();
                if (health == null) { member.Dispose(); continue; }
                if (health.IsAlive()) { member.Dead = false; continue; }
                if (!member.Dead) Death(member, null);
                if (state != "running" || Time.unscaledTime < member.RespawnAt) continue;
                var respawner = actor.GetComponent<Respawner>();
                if (respawner == null || respawner.ScheduleRespawnOnDeath) continue;
                var best = spawns.Where(s => s.Entity.Alive && (s.Team == member.Team || s.Team == "*"))
                    .Select(s => s.Entity.Object).Where(marker => marker.activeInHierarchy && !members.Keys.Any(other => other != actor && TacticalPerception.Living(other) && (other.transform.position - marker.transform.position).sqrMagnitude < 2.25f)).OrderByDescending(marker => SpawnSafety(marker, actor)).FirstOrDefault();
                if (best == null) continue;
                member.RespawnAt = float.PositiveInfinity;
                try { respawner.Respawn(best.transform.position, best.transform.rotation, true); }
                catch (Exception ex) { Debug.LogWarning("Horizen match respawn failed: " + ex.Message); }
            }
        }
        private float SpawnSafety(GameObject marker, GameObject actor)
        {
            var nearest = float.MaxValue;
            foreach (var enemy in Enemies(actor)) nearest = Mathf.Min(nearest, (enemy.transform.position - marker.transform.position).sqrMagnitude);
            return nearest;
        }
        private void Reset()
        {
            registration?.Dispose(); registration = null; owner = null; server = null;
            foreach (var member in members.Values.ToArray()) member.Dispose();
            scores.Clear(); resources.Clear(); spawns.Clear(); memories.Clear(); noises.Clear(); queues.Clear(); covers.Clear();
            scoreboard = null; lastScoreboard = null;
            state = "idle"; winner = string.Empty;
        }
        public void Dispose() { if (disposed) return; Reset(); disposed = true; }
        private sealed class MatchLifetime : IDisposable
        {
            private readonly TacticalMatch match;
            internal MatchLifetime(TacticalMatch match) { this.match = match; }
            public void Dispose() => match.Reset();
        }
        private sealed class Member : IDisposable
        {
            private readonly TacticalMatch match;
            internal readonly EntityRecord Entity;
            internal readonly string Team;
            internal ResourceScope.Registration Registration;
            internal bool Subscribed, Dead;
            internal int Kills, Deaths;
            internal float RespawnAt;
            internal Member(TacticalMatch match, EntityRecord entity, string team) { this.match = match; Entity = entity; Team = team; }
            internal void OnDeath(Vector3 position, Vector3 force, GameObject attacker) => match.Death(this, attacker);
            public void Dispose()
            {
                Registration?.Dispose(); Registration = null;
                if (Subscribed && Entity.Object != null) NativeEvents.UnregisterEvent<Vector3, Vector3, GameObject>(Entity.Object, "OnDeath", OnDeath);
                Subscribed = false; match.members.Remove(Entity.Object); match.ReleaseCover(Entity.Object);
            }
        }
    }
}
