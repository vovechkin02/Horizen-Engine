using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Networking.Characters;
using MoonSharp.Interpreter;
using Unity.Netcode;
using static Horizen.Entities.LuaValues;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        private readonly Dictionary<ulong, (double Deadline, double NextAttempt)> reconnectPending = new Dictionary<ulong, (double, double)>();

        private void RegisterReconnect(Table module)
        {
            Bind(module, "enableReconnect", 2, 2, a => EnableReconnect(ParseId(a[0]), Gameplay.StageNineValues.Positive(a[1], 3600)));
            Bind(module, "getReconnectStatus", 1, 1, a =>
            {
                Server(); RequireVariableSession(); PruneRecipeReservations();
                var subject = Identity(a[0]);
                if (!recipeReservations.TryGetValue(subject, out var reservation) || !reservation.Automatic) return DynValue.Nil;
                var obj = reservation.Simulation.Proxy;
                return Row(("remaining", DynValue.NewNumber(Math.Max(0, reservation.Expires - scheduler.RealTime))),
                    ("character", obj != null && obj.IsSpawned ? Wrap(obj.NetworkObject) : DynValue.Nil),
                    ("connected", DynValue.NewBoolean(identities.Any(pair => pair.Value == subject && PeerReady(pair.Key) && controls.TryGetValue(pair.Key, out var assignment) && obj != null && assignment.Object == obj.NetworkObject))));
            });
        }

        /// <summary>Opt-in retention of one authoritative avatar for the same newly admitted named identity.</summary>
        private DynValue EnableReconnect(ulong peer, float grace)
        {
            Server(); RequireVariableSession();
            if (!PeerReady(peer) || !identities.TryGetValue(peer, out var subject) || !controls.TryGetValue(peer, out var assignment) || !ValidControl(assignment) || !TryGetRecipeSimulation(assignment.Object, out var simulation))
                throw new InvalidOperationException("Reconnect retention requires a named, ready, controlled recipe avatar.");
            ReserveRecipeIdentity(simulation, subject, assignment.Policy, grace);
            var reservation = recipeReservations[subject];
            reservation.Automatic = true; reservation.Grace = grace;
            return DynValue.True;
        }

        private void QueueReconnect(ulong peer)
        {
            if (!identities.TryGetValue(peer, out var subject) || !recipeReservations.TryGetValue(subject, out var reservation) || !reservation.Automatic || scheduler.RealTime >= reservation.Expires) return;
            reconnectPending[peer] = (Math.Min(reservation.Expires, scheduler.RealTime + 5), scheduler.RealTime);
        }

        private void CancelReconnect(ulong peer, bool release)
        {
            reconnectPending.Remove(peer);
            if (release && identities.TryGetValue(peer, out var subject) && recipeReservations.TryGetValue(subject, out var reservation) && reservation.Automatic)
                recipeReservations.Remove(subject);
        }

        private void RetainDisconnect(ulong peer)
        {
            reconnectPending.Remove(peer);
            if (identities.TryGetValue(peer, out var subject) && recipeReservations.TryGetValue(subject, out var reservation) && reservation.Automatic &&
                controls.TryGetValue(peer, out var assignment) && reservation.Simulation.Proxy != null && reservation.Simulation.Proxy.NetworkObject == assignment.Object)
                reservation.Expires = scheduler.RealTime + reservation.Grace;
        }

        private void PollReconnect()
        {
            if (manager == null || !manager.IsServer || wireScope == null || !wireReady) return;
            var now = scheduler.RealTime;
            // Retention starts when control ends, not when a long-running player first opts in.
            foreach (var pair in identities)
            {
                try
                {
                    if (recipeReservations.TryGetValue(pair.Value, out var reservation) && reservation.Automatic &&
                    controls.TryGetValue(pair.Key, out var assignment) && reservation.Simulation.Proxy != null && reservation.Simulation.Proxy.NetworkObject == assignment.Object && ValidControl(assignment))
                        reservation.Expires = now + reservation.Grace;
                }
                catch (Exception) { WarnWire("Reconnect retention authority check failed."); }
            }
            foreach (var pair in reconnectPending.ToArray())
            {
                var peer = pair.Key;
                if (now >= pair.Value.Deadline || !PeerReady(peer) || !identities.TryGetValue(peer, out var subject) || !recipeReservations.TryGetValue(subject, out var reservation) || !reservation.Automatic || now >= reservation.Expires)
                { reconnectPending.Remove(peer); continue; }
                if (controls.ContainsKey(peer)) { reconnectPending.Remove(peer); continue; }
                if (now < pair.Value.NextAttempt || sceneChange != null || sceneFault) continue;
                reconnectPending[peer] = (pair.Value.Deadline, now + 0.25);
                var proxy = reservation.Simulation.Proxy;
                if (proxy == null || !proxy.IsSpawned || controlQuarantine.ContainsKey(proxy.NetworkObject) || controls.Values.Any(value => value.Object == proxy.NetworkObject)) continue;
                try
                {
                    if (!ReclaimRecipe(peer).Boolean) continue;
                    reconnectPending.Remove(peer);
                    Emit("network.controlReclaimed", Row(("client", Id(peer)), ("character", Wrap(proxy.NetworkObject))));
                }
                catch (Exception) { WarnWire("Reserved avatar could not yet be reclaimed."); }
            }
        }
    }
}
