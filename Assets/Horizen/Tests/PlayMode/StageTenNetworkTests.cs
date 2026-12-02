using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using MoonSharp.Interpreter;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Exercises an actual local NGO host, prefab registration and authoritative lifetime.</summary>
    public sealed class StageTenNetworkTests
    {
        [UnityTest]
        public IEnumerator Host_RegistersSpawnsDespawnsAndStops()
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
                assert(Network.configure())
                assert(await(Network.registerPrefab('sample','network/prefabs/sample'))=='sample')
                assert(not pcall(Network.registerPrefab,'sample','network/prefabs/sample'))
                assert(not pcall(function() await(Network.registerPrefab('bad','prefabs/horizen-sample')) end))
                assert(#Network.getPrefabs()==1)
                assert(not pcall(function() await(Entity.spawn('network/prefabs/sample')) end))
                local status=await(Network.startHost({port=18777,timeout=10}))
                assert(status.role=='host' and status.listening and status.connected)
                assert(Network.getLocalClientId()=='0' and #Network.getClients()==1)
                assert(not pcall(Scenes.load,'scenes/Stage4LevelA'))
                local obj=Network.spawn('sample',{position=Vector3.new(3,1,0)})
                local info=Network.getInfo(obj)
                assert(type(info.id)=='string' and info.owner=='0' and info.isOwner)
                assert(Network.find(info.id)==obj and obj:isAlive())
                assert(not Network.Characters.canWrite(obj))
                assert(#Network.Characters.getAll()==0)
                assert(not pcall(Network.Characters.getSnapshot,obj))
                assert(not pcall(Network.Characters.spawn,'sample'))
                assert(not pcall(Network.Characters.damage,obj,1))
                assert(not pcall(function() obj:setPosition(Vector3.zero()) end))
                assert(not pcall(Entity.destroy,obj))
                assert(not pcall(Network.changeOwnership,obj,'18446744073709551615'))
                assert(Network.despawn(obj))
                assert(not obj:isAlive() and Network.find(info.id)==nil)
                await(Time.nextFrame())
                assert(await(Network.stop()))
                assert(not Network.getStatus().listening)
                Log.info('stage10 complete')
            end}", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 40;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ",log.Errors));
            Assert.That(log.Entries, Does.Contain("stage10 complete"));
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
