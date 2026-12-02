using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Qualifies real Addressable scene transitions, resource ownership and lifecycle callbacks.</summary>
    public sealed class SceneLifecycleTests
    {
        [UnityTest]
        public IEnumerator Scenes_TransitionUnloadsPreviousAndClosesScope()
        {
            // The bootstrap sample uses the same scene assets during its own startup.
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
            game.Start(GameManifest.Load(), @"local Game = {}
                function Game.main()
                    local a = await(Scenes.load('scenes/Stage4LevelA'))
                    assert(Scenes.getActive() == a and Scenes.find(a.address) == a)
                    local scope = Scenes.getScope(a)
                    local entity = Entity.create({name='hz-scene-test'}, scope)
                    local found = false
                    for _, root in ipairs(Scenes.getRoots(a)) do if root == entity then found = true end end
                    assert(found)
                    local b = await(Scenes.load('scenes/Stage4LevelB', false))
                    assert(Scenes.getActive() == a and Scenes.isLoaded(b))
                    assert(await(Scenes.transition(b.address)) == b)
                    assert(not Scenes.isLoaded(a) and not entity:isAlive() and Resources.isClosed(scope))
                    assert(Scenes.getActive() == b)
                    await(Scenes.unload(b))
                    assert(#Scenes.getAll() == 0 and Scenes.getActive() == nil)
                    Log.info('complete')
                end
                function Game.onSceneLoaded(scene) Log.info('loaded:' .. scene.address) end
                function Game.onSceneActivated(scene) Log.info('active:' .. scene.address) end
                function Game.onSceneUnloaded(scene) Log.info('unloaded:' .. scene.address) end
                return Game", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 30;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Is.EqualTo(new[] {
                "loaded:scenes/Stage4LevelA", "active:scenes/Stage4LevelA", "loaded:scenes/Stage4LevelB",
                "active:scenes/Stage4LevelB", "unloaded:scenes/Stage4LevelA", "unloaded:scenes/Stage4LevelB", "complete" }));
            Assert.That(GameObject.Find("hz-scene-test"), Is.Null);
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
