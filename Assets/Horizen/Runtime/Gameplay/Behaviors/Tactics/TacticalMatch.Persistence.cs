using System;
using System.Linq;
using System.Collections.Generic;
using Horizen.Gameplay.Behaviors.Graphs;
using Horizen.Persistence;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Traits;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay.Behaviors.Tactics
{
    internal sealed partial class TacticalMatch
    {
        private string scoreboard;
        private float nextScoreboard;
        private byte[] lastScoreboard;

        /// <summary>Public match information contains no entity handles or private combat state.</summary>
        private DynValue PublicStatus()
        {
            var result = new Table(script);
            var teams = new Table(script);
            result.Set("state", DynValue.NewString(state));
            result.Set("winner", DynValue.NewString(winner));
            result.Set("remaining", DynValue.NewNumber(state == "running" ? Mathf.CeilToInt(Mathf.Max(0, end - Time.unscaledTime)) : 0));
            foreach (var pair in scores.OrderBy(pair => pair.Key, StringComparer.Ordinal)) teams.Set(pair.Key, DynValue.NewNumber(pair.Value));
            result.Set("scores", DynValue.NewTable(teams));
            return DynValue.NewTable(result);
        }

        private DynValue BindScoreboard(DynValue value)
        {
            RequireMatch();
            if (value.IsNil()) { scoreboard = null; lastScoreboard = null; return DynValue.True; }
            if (server == null) throw new ScriptRuntimeException("A server match is required.");
            var name = String(value);
            var snapshot = PublicStatus();
            network.PublishTacticalScoreboard(name, snapshot);
            scoreboard = name;
            lastScoreboard = LuaDataCodec.Encode(snapshot);
            nextScoreboard = Time.unscaledTime + 0.25f;
            return DynValue.True;
        }

        private void PollScoreboard()
        {
            if (scoreboard == null || !Authority || Time.unscaledTime < nextScoreboard) return;
            nextScoreboard = Time.unscaledTime + 0.25f;
            try
            {
                var snapshot = PublicStatus();
                var bytes = LuaDataCodec.Encode(snapshot);
                if (lastScoreboard != null && lastScoreboard.SequenceEqual(bytes)) return;
                network.PublishTacticalScoreboard(scoreboard, snapshot);
                lastScoreboard = bytes;
            }
            catch (Exception error)
            {
                Debug.LogWarning("Horizen scoreboard publication disabled: " + error.Message);
                scoreboard = null; lastScoreboard = null;
            }
        }

        /// <summary>Captures scoring, timers and roster identities; no native combat or physics state is serialized.</summary>
        private DynValue Checkpoint(DynValue input)
        {
            RequireMatch();
            var references = new StableEntityReferences(script, entities, input);
            var snapshot = new Table(script);
            snapshot.Set("schema", DynValue.NewNumber(1));
            snapshot.Set("state", DynValue.NewString(state));
            snapshot.Set("winner", DynValue.NewString(winner));
            snapshot.Set("duration", DynValue.NewNumber(duration));
            snapshot.Set("scoreLimit", DynValue.NewNumber(limit));
            snapshot.Set("respawnDelay", DynValue.NewNumber(respawnDelay));
            snapshot.Set("remaining", DynValue.NewNumber(state == "running" ? Mathf.Max(0, end - Time.unscaledTime) : 0));
            var teams = new Table(script);
            foreach (var pair in scores) teams.Set(pair.Key, DynValue.NewNumber(pair.Value));
            snapshot.Set("scores", DynValue.NewTable(teams));
            var roster = new Table(script);
            foreach (var member in members.Values)
            {
                if (!member.Entity.Alive || !CanMutate(member.Entity.Object)) throw new ScriptRuntimeException("Match roster changed.");
                var health = member.Entity.Object.GetComponent<Health>();
                if (health == null || member.Dead == health.IsAlive()) throw new ScriptRuntimeException("Native life state has not converged with the match roster.");
                var row = new Table(script);
                row.Set("team", DynValue.NewString(member.Team));
                row.Set("kills", DynValue.NewNumber(member.Kills));
                row.Set("deaths", DynValue.NewNumber(member.Deaths));
                row.Set("dead", DynValue.NewBoolean(member.Dead));
                if (member.Dead && !float.IsPositiveInfinity(member.RespawnAt)) row.Set("respawn", DynValue.NewNumber(Mathf.Max(0, member.RespawnAt - Time.unscaledTime)));
                roster.Set(references.Key(member.Entity.Object), DynValue.NewTable(row));
            }
            snapshot.Set("roster", DynValue.NewTable(roster));
            return LuaDataCodec.Copy(script, DynValue.NewTable(snapshot));
        }

        /// <summary>Restores only into an already reconstructed, configured roster with identical native life state.</summary>
        private DynValue RestoreMatch(DynValue input, DynValue mapping)
        {
            RequireMatch();
            if (state != "configured") throw new ScriptRuntimeException("Configure and join the reconstructed match before restoring.");
            var references = new StableEntityReferences(script, entities, mapping);
            var snapshot = Table(LuaDataCodec.Copy(script, input));
            BehaviorCompiler.Keys(snapshot, "schema", "state", "winner", "duration", "scoreLimit", "respawnDelay", "remaining", "scores", "roster");
            if (BehaviorValues.Integer(snapshot.Get("schema")) != 1 || Number(snapshot.Get("duration")) != duration || BehaviorValues.Integer(snapshot.Get("scoreLimit")) != limit || Number(snapshot.Get("respawnDelay")) != respawnDelay) throw new ScriptRuntimeException("Match checkpoint configuration mismatch.");
            var nextState = String(snapshot.Get("state"));
            if (nextState != "configured" && nextState != "running" && nextState != "finished") throw new ScriptRuntimeException("Invalid checkpoint match state.");
            var remaining = Range(snapshot.Get("remaining"), 0, duration);
            var winnerValue = snapshot.Get("winner");
            if (winnerValue.Type != DataType.String || winnerValue.String.Length > 512) throw new ScriptRuntimeException("Invalid checkpoint winner.");
            var nextWinner = winnerValue.String;
            var teamValues = Table(snapshot.Get("scores"));
            if (teamValues.Pairs.Count() != scores.Count || nextWinner != string.Empty && (nextState != "finished" || !scores.ContainsKey(nextWinner))) throw new ScriptRuntimeException("Match checkpoint team mismatch.");
            var nextScores = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var team in scores.Keys) nextScores.Add(team, BehaviorValues.Integer(teamValues.Get(team), 0, 100000));
            var rows = Table(snapshot.Get("roster"));
            if (rows.Pairs.Count() != members.Count) throw new ScriptRuntimeException("Match checkpoint roster mismatch.");
            var changes = new List<(Member Member, int Kills, int Deaths, bool Dead, float Respawn)>();
            var seen = new HashSet<Member>();
            foreach (var pair in rows.Pairs)
            {
                var entity = references.Resolve(String(pair.Key));
                if (!members.TryGetValue(entity.Object, out var member) || !seen.Add(member) || !CanMutate(entity.Object)) throw new ScriptRuntimeException("Unknown checkpoint member.");
                var row = Table(pair.Value);
                BehaviorCompiler.Keys(row, "team", "kills", "deaths", "dead", "respawn");
                var dead = Boolean(row.Get("dead"));
                var health = entity.Object.GetComponent<Health>();
                if (String(row.Get("team")) != member.Team || health == null || dead == health.IsAlive()) throw new ScriptRuntimeException("Member team or native life state mismatch.");
                var respawn = row.Get("respawn");
                if (!dead && !respawn.IsNil()) throw new ScriptRuntimeException("Live member cannot have a respawn timer.");
                var delay = respawn.IsNil() ? float.PositiveInfinity : Range(respawn, 0, 600);
                changes.Add((member, BehaviorValues.Integer(row.Get("kills"), 0, 100000), BehaviorValues.Integer(row.Get("deaths"), 0, 1000000), dead, delay));
            }
            if (nextState == "running" && (members.Count < 2 || members.Values.Select(member => member.Team).Distinct().Count() < 2 || remaining <= 0 || nextScores.Values.Any(score => score >= limit))) throw new ScriptRuntimeException("Invalid running match checkpoint.");
            foreach (var pair in nextScores) scores[pair.Key] = pair.Value;
            foreach (var change in changes)
            {
                change.Member.Kills = change.Kills; change.Member.Deaths = change.Deaths; change.Member.Dead = change.Dead;
                change.Member.RespawnAt = Time.unscaledTime + change.Respawn;
            }
            // Transient tactical observations and reservations are intentionally reconstructed by running agents.
            memories.Clear(); noises.Clear(); queues.Clear(); covers.Clear();
            state = nextState; winner = nextWinner; end = Time.unscaledTime + remaining;
            Emit("restored", PublicStatus());
            return DynValue.True;
        }
    }
}
