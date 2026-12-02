using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Opt-in local native-character test; requires an authored vendor network fixture.</summary>
    public sealed class StageTwelveCharacterTests
    {
        [UnityTest, Explicit("Requires configured GreedyVox NetCodeManager and an authored Stage 12 character Addressable at network/prefabs/stage12-character.")]
        public IEnumerator Host_ExecutesNativeDamageAndPublishesSnapshot()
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
            game.Start(GameManifest.Load(), @"local function waitFor(check)
                for i=1,100 do local v=check(); if v then return v end; await(Time.waitRealtime(0.1)) end
                error('Timed out waiting for native state')
            end
            return {main=function()
                await(Network.registerPrefab('npc','network/prefabs/stage12-character'))
                await(Network.startHost({port=18779,timeout=10}))
                local c=Network.Characters.spawn('npc',{position=Vector3.new(0,1,0)})
                waitFor(function() return Network.Characters.canWrite(c) end)
                local initial=waitFor(function() local s=Network.Characters.getSnapshot(c); if s.ready and not s.public.unavailable then return s end end)
                assert(initial.public.hasHealth and initial.public.health>2 and initial.private and initial.serverOwned)
                assert(Network.Characters.getAll()[1]==c)
                assert(not pcall(function() c.health:damage(1) end))
                assert(not pcall(Network.Characters.teleport,c,{x=0/0,y=0,z=0}))
                assert(not pcall(Network.Characters.startAbility,c,0))
                assert(not pcall(Network.changeOwnership,c,'0'))
                await(Time.waitRealtime(2))
                assert(Network.Characters.damage(c,1))
                waitFor(function() local s=Network.Characters.getSnapshot(c); return s.public.health+s.public.shield < initial.public.health+initial.public.shield end)
                assert(Network.Characters.heal(c,1))
                waitFor(function() local s=Network.Characters.getSnapshot(c); return math.abs(s.public.health+s.public.shield-initial.public.health-initial.public.shield)<0.01 end)
                assert(Network.Characters.teleport(c,Vector3.new(3,1,0)))
                waitFor(function() return math.abs(Network.Characters.getSnapshot(c).public.position.x-3)<0.1 end)
                assert(Network.despawn(c))
                assert(not c:isAlive() and not pcall(Network.Characters.damage,c,1))
                assert(await(Network.stop()))
                Log.info('stage12 native character complete')
            end}", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 55;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("stage12 native character complete"));
        }

        private sealed class TestLog : IGameLog
        {
            internal readonly List<string> Entries = new List<string>();
            internal readonly List<string> Errors = new List<string>();
            public void Info(string message) => Entries.Add(message);
            public void Warning(string message) => Entries.Add(message);
            public void Error(string message) => Errors.Add(message);
        }
    }
}
