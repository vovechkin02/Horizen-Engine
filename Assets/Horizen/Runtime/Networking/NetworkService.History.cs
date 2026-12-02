using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Networking.Characters;
using MoonSharp.Interpreter;
using Unity.Netcode;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        private readonly Dictionary<NetworkObject, RecipePoseHistory> history = new Dictionary<NetworkObject, RecipePoseHistory>();
        private readonly RaycastHit[] historicalOcclusion = new RaycastHit[64];
        private bool historyEnabled;
        private double nextHistory;
        private float historicalRadius = 0.5f, historicalHeight = 1;
        private int historicalMask = -1;

        private void RegisterHistory(Table module)
        {
            Bind(module, "configureHistory", 1, 1, a =>
            {
                Server(); RequireVariableSession();
                var row = Table(a[0]); ControlIntentPolicy.Keys(row, "enabled", "radius", "height", "occlusionMask");
                var enabled = Boolean(row.Get("enabled"));
                var radius = row.Get("radius").IsNil() ? 0.5f : Gameplay.StageNineValues.Positive(row.Get("radius"), 1);
                var height = row.Get("height").IsNil() ? 1 : Gameplay.StageNineValues.Positive(row.Get("height"), 3, true);
                var mask = row.Get("occlusionMask").IsNil() ? -1 : Gameplay.StageNineValues.Integer(row.Get("occlusionMask"), int.MinValue, int.MaxValue);
                if (mask == 0) throw new ArgumentException("Historical query requires an occlusion mask.");
                ClearHistory(); historyEnabled = enabled; historicalRadius = radius; historicalHeight = height; historicalMask = mask;
                return DynValue.True;
            });
            Bind(module, "queryHistory", 3, 3, a => QueryHistory(ParseId(a[0]), Gameplay.StageNineValues.Positive(a[1], 0.25f, true), Gameplay.StageNineValues.Positive(a[2], 100)));
        }

        private void ClearHistory() { history.Clear(); nextHistory = 0; }

        private void PollHistory()
        {
            if (!historyEnabled || manager == null || !manager.IsServer || sceneChange != null || sceneFault || wireScope == null)
            { if (history.Count != 0) ClearHistory(); return; }
            var now = scheduler.RealTime;
            if (now < nextHistory) return;
            nextHistory = now + 0.05;
            var live = new HashSet<NetworkObject>();
            foreach (var simulation in recipeSimulations.Values)
            {
                try
                {
                    if (simulation.Proxy == null || !simulation.Record.Alive) continue;
                    var obj = simulation.Proxy.NetworkObject;
                    if (!TryGetRecipeSimulation(obj, out _)) continue;
                    var native = simulation.Record.Locomotion;
                    if (!native.Alive || !native.isActiveAndEnabled) continue;
                    live.Add(obj);
                    if (!history.TryGetValue(obj, out var track)) history.Add(obj, track = new RecipePoseHistory());
                    var assignment = controls.Values.FirstOrDefault(value => value.Object == obj);
                    var generation = assignment != null && assignment.LookActive && now < assignment.Expires && !assignment.StopPending ? assignment.Generation : 0;
                    var origin = generation != 0 ? assignment.LookSource.LookPosition(false) : native.transform.position;
                    var direction = generation != 0 ? assignment.LookDirection : native.transform.forward;
                    track.Add(new RecipePoseHistory.Sample(now, native.transform.position + native.Up * historicalHeight, origin, direction, generation));
                }
                catch (Exception) { WarnWire("Historical sample rejected."); }
            }
            foreach (var key in history.Keys.Where(key => !live.Contains(key)).ToArray()) history.Remove(key);
        }

        /// <summary>Returns a conservative historical candidate, not a native hit or damage authorization.</summary>
        private DynValue QueryHistory(ulong peer, float age, float range)
        {
            Server(); RequireVariableSession();
            if (!historyEnabled || sceneChange != null || sceneFault || !PeerReady(peer) || !controls.TryGetValue(peer, out var assignment) || !ValidControl(assignment) ||
                !assignment.Policy.Look || !assignment.LookActive || assignment.StopPending || scheduler.RealTime >= assignment.Expires || !history.TryGetValue(assignment.Object, out var shooter)) return DynValue.Nil;
            var at = scheduler.RealTime - age;
            if (!shooter.TrySample(at, out var from) || from.Generation != assignment.Generation || from.Direction.sqrMagnitude < 0.5f) return DynValue.Nil;
            var direction = from.Direction.normalized;
            NetworkObject nearest = null; var best = range;
            foreach (var pair in history)
            {
                if (pair.Key == assignment.Object || pair.Key == null || !pair.Key.IsNetworkVisibleTo(peer) || !TryGetRecipeSimulation(pair.Key, out var simulation) || !simulation.Record.Locomotion.Alive || !simulation.Record.Locomotion.isActiveAndEnabled) continue;
                if (!pair.Value.TrySample(at, out var target) || !RecipePoseHistory.Intersect(from.Origin, direction, target.Center, historicalRadius, range, out var distance) || distance >= best) continue;
                nearest = pair.Key; best = distance;
            }
            if (nearest == null || !TryGetRecipeSimulation(nearest, out var hitSimulation)) return DynValue.Nil;
            // Current world occlusion is deliberately conservative. Historical cover and native hitboxes are not rewound.
            var shooterRoot = RequireControlledNative(assignment.Object).transform;
            var targetRoot = hitSimulation.Record.Locomotion.transform;
            var count = Physics.RaycastNonAlloc(from.Origin, direction, historicalOcclusion, best, historicalMask, QueryTriggerInteraction.Ignore);
            if (count == historicalOcclusion.Length) return DynValue.Nil;
            for (var i = 0; i < count; i++)
            {
                var collider = historicalOcclusion[i].collider;
                if (collider != null && !collider.transform.IsChildOf(shooterRoot) && !collider.transform.IsChildOf(targetRoot)) return DynValue.Nil;
            }
            return Row(("candidate", Wrap(nearest)), ("distance", DynValue.NewNumber(best)), ("age", DynValue.NewNumber(age)),
                ("origin", Vector(script, from.Origin)), ("direction", Vector(script, direction)), ("approximate", DynValue.True));
        }
    }
}
