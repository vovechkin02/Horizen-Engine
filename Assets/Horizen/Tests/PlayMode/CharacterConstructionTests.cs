using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Exercises native UCC runtime assembly and Addressable model ownership in Play Mode.</summary>
    public sealed class CharacterConstructionTests
    {
        [UnityTest]
        public IEnumerator Character_CreateAndDestroy_WithAddressableModel()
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
                local scope = Resources.createScope('character-test')
                local a = await(Character.create({id='npc-test', name='hz-character-test', controller='ai',
                    model='prefabs/horizen-sample', health=false, standardAbilities=false}, scope))
                assert(a == Character.find('npc-test') and a == Character.attach(a))
                assert(a:getController() == 'ai' and #Character.getNPCs() == 1)
                assert(a:isAlive() and a:isCharacterAlive())
                assert(not pcall(function() await(Character.create({id='npc-test'})) end))
                a:teleport(Vector3.new(2,3,4))
                assert(a:getPosition().x == 2)
                a:deactivate(); assert(not a:isActive())
                a:activate(); assert(a:isActive())
                Resources.close(scope)
                assert(not a:isAlive() and not Character.exists('npc-test'))
                Log.info('character complete')
            end}", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 30;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("character complete"));
            game.Dispatch("update");
            yield return null;
            Assert.That(GameObject.Find("hz-character-test"), Is.Null);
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
