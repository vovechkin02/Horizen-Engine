using System;
using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Qualifies the native multi-scene and live-character archive reconstruction paths.</summary>
    public sealed class CompletionThreePriorityEightWorldTests
    {
        [UnityTest]
        public IEnumerator MultipleLoadedScenesRestoreStableGraphReferences()
        {
            var previous = SceneManager.GetActiveScene();
            var extra = SceneManager.CreateScene("HorizenArchive28-" + Guid.NewGuid().ToString("N"));
            var moved = false;
            try
            {
                SceneManager.SetActiveScene(previous);
                yield return Run(@"return {main=function()
                    local source=Resources.createScope('archive28-source')
                    local a=Entity.create({name='Archive28A'},source)
                    local b=Entity.create({name='Archive28B'},source)
                    Log.info('archive28 move source');await(Time.nextFrame())
                    local graph=Behavior.compile({blackboard={target={type='entity'}},root={type='waitFrames',frames=300}},source)
                    local agent=Behavior.attach(a,graph,{start=false},source);agent:set('target',b)
                    assert(not pcall(WorldArchive.capture,{entities={a=a,b=b}}))
                    local snapshot=WorldArchive.capture({entities={a=a,b=b},multiScene=true})
                    assert(snapshot.entities.a.sceneKey~=snapshot.entities.b.sceneKey)
                    Resources.close(source);await(Time.nextFrame())
                    local world=await(WorldArchive.restore(snapshot))
                    assert(Behavior.get(world.entities.a):get('target')==world.entities.b)
                    Log.info('archive28 inspect destination');await(Time.nextFrame())
                    world:close();Log.info('completion3 priority8 verified')
                end}", log =>
                {
                    if (!moved && log.Entries.Contains("archive28 move source"))
                    {
                        var target = GameObject.Find("Archive28B"); Assert.That(target, Is.Not.Null);
                        SceneManager.MoveGameObjectToScene(target, extra); moved = true;
                    }
                    if (log.Entries.Remove("archive28 inspect destination"))
                    {
                        Assert.That(GameObject.Find("Archive28A").scene, Is.EqualTo(previous));
                        Assert.That(GameObject.Find("Archive28B").scene, Is.EqualTo(extra));
                        Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(previous));
                    }
                });
                Assert.That(moved, Is.True);
            }
            finally
            {
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                if (extra.IsValid() && extra.isLoaded) SceneManager.UnloadSceneAsync(extra);
            }
        }

        [UnityTest]
        public IEnumerator LiveWorldArchivePreservesNativeCharacterAndLuaComponentState()
        {
            yield return Run(@"return {main=function()
                local scope=Resources.createScope('archive28-character')
                local actor=await(Character.create({controller='ai',health=true,standardAbilities=false,position=Vector3.new(20,900,0)},scope))
                await(Time.nextFrame());await(Time.nextFrame());actor:setGravity(0);actor:setMass(3)
                actor.health:setInvincible(true)
                local definition={};WorldArchive.registerComponent('game.stats',definition)
                local token=Entity.attachScript(actor,'game.stats',definition,{team='red'})
                Component.getScriptState(token).experience=42
                local archive=WorldArchive.capture({entities={actor=actor},liveState=true})
                assert(archive.entities.actor.live.mass==3 and archive.entities.actor.live.health.invincible)
                local world=await(WorldArchive.restore(archive))
                local restored=world.entities.actor
                assert(restored~=actor and restored:getMass()==3 and restored.health:isInvincible())
                assert(Component.getScriptState(world.components.actor['game.stats']).experience==42)
                world:close();Resources.close(scope)
                Log.info('completion3 priority8 verified')
            end}");
        }

        [UnityTest]
        public IEnumerator GeneratedArticulationRestoresHierarchyAndDrive()
        {
            yield return Run(@"return {main=function()
                local source=Resources.createScope('archive28-articulation')
                local root=Entity.create({name='Root',active=false},source)
                Physics.createArticulation(root,{immovable=true,gravity=false})
                local link=Entity.create({name='Link',parent=root},source)
                Physics.addCollider(link,'box',{size=Vector3.new(1,1,1)})
                local arm=Physics.createArticulation(link,{joint='RevoluteJoint',motion='LimitedMotion',gravity=false})
                arm:setDrive({lower=-45,upper=45,stiffness=100,damping=10,force=100,target=20})
                root:setActive(true);await(Time.nextFrame())
                local archive=WorldArchive.capture({entities={root=root,link=link}})
                assert(archive.entities.link.articulation.xDrive.target==20)
                local invalid=Data.copy(archive);invalid.entities.link.parent=nil;assert(not pcall(WorldArchive.validate,invalid))
                Resources.close(source);await(Time.nextFrame())
                local world=await(WorldArchive.restore(archive));await(Time.nextFrame())
                local next=WorldArchive.capture({entities=world.entities})
                assert(next.entities.link.articulation.xDrive.target==20 and #next.entities.link.articulation.position==1)
                assert(world.entities.link:getParent()==world.entities.root)
                world:close();Log.info('completion3 priority8 verified')
            end}");
        }

        [UnityTest, Explicit("Requires Setup Sample Game, rebuilt Addressables and an available NGO port.")]
        public IEnumerator ServerArchiveRestoresSelectedVariablesWithNewCarrierIdentities()
        {
            yield return Run(@"return {main=function()
                await(Network.registerPrefab('recipe','network/prefabs/recipe-carrier'))
                await(Network.startHost({port=18828,timeout=15}));await(Network.awaitReady())
                local actor=await(Network.Recipes.spawn({schema=1,carrier='recipe',character=Character.makeRecipe({controller='ai',health=true,standardAbilities=false,position=Vector3.new(20,900,0)})}))
                Network.Variables.create({name='archive.score',type='integer',value=42})
                Network.Variables.create({name='archive.private',type='string',value='server',readPermission='server'})
                Network.Variables.create({name='archive.actor',type='networkObject',value=actor})
                local checkpoint=Network.Recipes.captureWorld({characters={actor=actor},variables={'archive.score','archive.private','archive.actor'}})
                assert(checkpoint.schema==2 and checkpoint.variables['archive.actor'].value=='actor')
                assert(not pcall(Network.Recipes.restoreWorld,checkpoint))
                Network.Variables.remove('archive.score');Network.Variables.remove('archive.private');Network.Variables.remove('archive.actor')
                Network.Recipes.despawn(actor);await(Time.nextFrame())
                local world=await(Network.Recipes.restoreWorld(checkpoint))
                assert(Network.Variables.get('archive.score')==42 and Network.Variables.get('archive.private')=='server')
                local second=Network.Recipes.captureWorld({characters={actor=world.characters.actor},variables={'archive.actor'}})
                assert(second.variables['archive.actor'].value=='actor')
                await(Network.stop());Log.info('completion3 priority8 verified')
            end}");
        }

        private static IEnumerator Run(string source, Action<TestLog> afterTick = null)
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 65;
            while (EngineBootstrapper.Current == null || EngineBootstrapper.Current.State == GameState.Starting)
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline)); yield return null;
            }
            Assert.That(EngineBootstrapper.Current.State, Is.EqualTo(GameState.Running));
            var log = new TestLog();
            using var game = new GameApplication(log);
            game.BeginStartup(); game.Start(GameManifest.Load(), source, "Test", true);
            afterTick?.Invoke(log);
            deadline = Time.realtimeSinceStartupAsDouble + 125;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime); afterTick?.Invoke(log); yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("completion3 priority8 verified"));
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
