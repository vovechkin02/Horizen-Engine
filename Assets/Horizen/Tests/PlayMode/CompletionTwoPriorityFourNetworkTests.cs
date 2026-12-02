using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Horizen.Assets;
using Horizen.Configuration;
using Horizen.Core;
using Horizen.Lifetimes;
using Horizen.Scripting;
using NUnit.Framework;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Exercises the actual approval callback and a real NGO host lifecycle. Synthetic approval peers do not connect over a transport.</summary>
    public sealed class CompletionTwoPriorityFourNetworkTests
    {
        [UnityTest]
        public IEnumerator NamedApprovalRejectsReplayExpiryReplacementAndDuplicateSubject()
        {
            yield return WaitForBootstrap();
            using (var root = new ResourceScope("admission-qualification"))
            using (var runtime = new LuaRuntime(GameManifest.Load(), new TestLog(), _ => { }, root, new AddressablesAssetProvider()))
            {
                runtime.Execute("Network.Admission.configure({tickets={},maxClients=2})", "configure");
                string Issue(string subject, double ttl = 60) => runtime.Execute($"return Network.Admission.issue('{subject}',{ttl.ToString(System.Globalization.CultureInfo.InvariantCulture)})", "issue").String;
                var network = typeof(LuaRuntime).GetProperty("Network", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(runtime);
                var callback = network.GetType().GetMethod("ApproveDirectConnection", BindingFlags.Instance | BindingFlags.NonPublic);
                bool Approve(ulong peer, string token)
                {
                    var request = new NetworkManager.ConnectionApprovalRequest { ClientNetworkId = peer, Payload = Encoding.ASCII.GetBytes(token) };
                    var response = new NetworkManager.ConnectionApprovalResponse();
                    callback.Invoke(network, new object[] { request, response });
                    Assert.That(response.CreatePlayerObject, Is.False);
                    Assert.That(response.Pending, Is.False);
                    return response.Approved;
                }
                var expired = Issue("expired", 0.1);
                runtime.Scheduler.TickUpdate(0.2, 0.2);
                Assert.That(Approve(21, expired), Is.False);
                var replaced = Issue("one");
                var first = Issue("one");
                Assert.That(first, Is.Not.EqualTo(replaced));
                Assert.That(Approve(21, replaced), Is.False);
                Assert.That(Approve(21, first), Is.True);
                Assert.That(Approve(22, first), Is.False);
                Assert.Catch<Exception>(() => Issue("one"));
                var second = Issue("two");
                Assert.That(Approve(22, second), Is.True);
                var overflow = Issue("three");
                Assert.That(Approve(23, overflow), Is.False);
                Assert.That(runtime.Execute("return Network.Admission.getStatus().identified", "status").Number, Is.EqualTo(2));
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator DirectHostPreservesTicketsAndRejectsNonCharacterPossession()
        {
            yield return WaitForBootstrap();
            var log = new TestLog();
            using var game = new GameApplication(log);
            game.BeginStartup();
            game.Start(GameManifest.Load(), @"return {main=function()
                assert(Network.Admission.configure({tickets={},maxClients=2}))
                local token=Network.Admission.issue('player-one',60)
                assert(#token==44 and Network.Admission.getStatus().remaining==1)
                await(Network.registerPrefab('sample','network/prefabs/sample'))
                assert(await(Network.startHost({port=18814,timeout=10})).role=='host')
                assert(await(Network.awaitReady()))
                assert(Network.Admission.getStatus().remaining==1)
                local object=Network.spawn('sample')
                assert(not pcall(Network.Control.assign,'0',object,{look=true,requireIdentity=true}))
                assert(Network.Admission.revokeIdentity('player-one'))
                assert(Network.Admission.getStatus().remaining==0)
                assert(not Network.Admission.revokeIdentity('player-one'))
                assert(not pcall(Network.Admission.configureCloud))
                Network.despawn(object)
                assert(await(Network.stop()))
                assert(Network.Admission.disable())
                Log.info('priority4 host complete')
            end}", "Test", true);
            var deadline = Time.realtimeSinceStartupAsDouble + 40;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("priority4 host complete"));
        }

        private static IEnumerator WaitForBootstrap()
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 65;
            while (EngineBootstrapper.Current == null || EngineBootstrapper.Current.State == GameState.Starting)
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline));
                yield return null;
            }
            Assert.That(EngineBootstrapper.Current.State, Is.EqualTo(GameState.Running));
        }
        private sealed class TestLog : IGameLog
        {
            internal readonly List<string> Entries = new List<string>();
            internal readonly List<string> Errors = new List<string>();
            public void Info(string message) => Entries.Add(message);
            public void Warning(string message) { }
            public void Error(string message) => Errors.Add(message);
        }
    }
}
