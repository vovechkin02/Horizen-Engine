using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Qualifies a real recipe-direct NGO server startup and shutdown, without claiming external authentication.</summary>
    public sealed class CompletionTwoPriorityTenDeploymentTests
    {
        [UnityTest, Explicit("Requires an empty bootstrap without vendor manager, Setup Sample Game, rebuilt Addressables and a free UDP port.")]
        public IEnumerator RecipeDirectRejectsUngatedStartupAndNativePrefabs()
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 65;
            while (EngineBootstrapper.Current == null || EngineBootstrapper.Current.State == GameState.Starting)
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline));
                yield return null;
            }
            Assert.That(EngineBootstrapper.Current.State, Is.EqualTo(GameState.Running));
            var manifest = GameManifest.Load();
            manifest.deployment.networkPolicy = "recipeDirect";
            var log = new TestLog();
            using var game = new GameApplication(log);
            game.BeginStartup();
            game.Start(manifest, @"return {main=function(context)
                assert(context.networkPolicy=='recipeDirect' and Network.getDeploymentPolicy()=='recipeDirect')
                assert(not pcall(Network.startServer,{port=18820}))
                assert(not pcall(Network.startClient,{port=18820}))
                assert(not pcall(Network.Admission.configure,{tickets={'non-named-qualification-12345678'}}))
                assert(not pcall(Network.Admission.configureCloud))
                assert(not pcall(Network.Scenes.configure,{'Priority3MapA'}))
                assert(Network.Admission.configure({tickets={},maxClients=2}))
                local ticket=Network.Admission.issue('qualification',60)
                assert(#ticket==44)
                await(Network.registerPrefab('recipe','network/prefabs/recipe-carrier'))
                assert(not pcall(function() await(Network.registerPrefab('ordinary','network/prefabs/sample')) end))
                assert(await(Network.startServer({port=18820,timeout=10})).role=='server')
                assert(await(Network.awaitReady()))
                assert(not pcall(Network.Admission.disable))
                local avatar=await(Network.Recipes.spawn({schema=1,carrier='recipe',character=Character.makeRecipe({controller='ai',standardAbilities=false,health=true,position=Vector3.new(0,100,0)})}))
                assert(Network.Recipes.getSnapshot(avatar).ready)
                assert(Network.Recipes.despawn(avatar))
                assert(await(Network.stop()))
                assert(Network.Admission.disable())
                Log.info('priority10 recipe-direct server complete')
            end}", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 65;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("priority10 recipe-direct server complete"));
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
