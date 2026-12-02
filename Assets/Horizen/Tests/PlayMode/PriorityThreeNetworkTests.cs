using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Exercises real NGO host scene lifecycle, admission setup and replicated loot.</summary>
    public sealed class PriorityThreeNetworkTests
    {
        [UnityTest]
        public IEnumerator Host_LoadsTransitionsAndUnloadsNativeMaps()
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 65;
            while (EngineBootstrapper.Current == null || EngineBootstrapper.Current.State == GameState.Starting)
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline));
                yield return null;
            }
            Assert.That(EngineBootstrapper.Current.State, Is.EqualTo(GameState.Running));
            var log = new TestLog();
            using var game = new GameApplication(log);
            game.BeginStartup();
            game.Start(GameManifest.Load(), @"return {main=function()
                assert(not pcall(Network.Scenes.configure,{'missing-scene'}))
                assert(Network.Scenes.configure({'Priority3MapA','Priority3MapB'}))
                assert(not pcall(Network.Admission.configure,{tickets={'short'}}))
                assert(not pcall(Network.Admission.configure,{tickets={'qualification-ticket-0123456789','qualification-ticket-0123456789'}}))
                assert(Network.Admission.configure({tickets={'qualification-ticket-0123456789'},maxClients=2}))
                assert(await(Network.registerPrefab('loot','network/prefabs/priority3-loot'))=='loot')
                assert(await(Network.startHost({port=18793,timeout=10})).role=='host')
                assert(Network.Admission.getStatus().remaining==1)
                assert(await(Network.Scenes.transition('Priority3MapA')).loaded)
                assert(Network.Scenes.getStatus().map=='Priority3MapA')
                assert(not pcall(Network.spawn,'loot'))
                local item=Network.Loot.spawn('loot',7001,3,{scene='Priority3MapA',position=Vector3.new(1,0,0)})
                assert(Network.Loot.get(item).amount==3 and Network.Loot.get(item).itemId==7001)
                assert(#Network.Loot.getAll()==1)
                assert(not pcall(Network.Control.assign,'0',item))
                assert(not pcall(Network.changeOwnership,item,'0'))
                assert(not pcall(Network.Variables.resync))
                assert(await(Network.Scenes.transition('Priority3MapB')).loaded)
                assert(Network.Scenes.getStatus().map=='Priority3MapB')
                assert(#Network.Scenes.getLoaded()==1)
                assert(not item:isAlive() and #Network.Loot.getAll()==0)
                assert(not await(Network.Scenes.unload('Priority3MapB')).loaded)
                assert(await(Network.stop()))
                assert(await(Network.Scenes.cleanup()))
                assert(Network.Admission.disable())
                assert(Network.Scenes.configure({}))
                Log.info('priority3 host complete')
            end}", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 100;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("priority3 host complete"));
        }

        private sealed class TestLog : IGameLog
        {
            internal readonly List<string> Entries = new List<string>();
            internal readonly List<string> Errors = new List<string>();
            public void Info(string value) => Entries.Add(value);
            public void Warning(string value) => Entries.Add(value);
            public void Error(string value) => Errors.Add(value);
        }
    }
}
