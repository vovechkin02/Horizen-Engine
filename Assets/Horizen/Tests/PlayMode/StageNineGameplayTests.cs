using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Exercises real Unity/UCC camera attachment and local player possession in Play Mode.</summary>
    public sealed class StageNineGameplayTests
    {
        [UnityTest]
        public IEnumerator NativeCamera_FollowsSwitchesViewAndReleasesOnScopeClosure()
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
                local scope=Resources.createScope('camera-test')
                local first=await(Character.create({id='camera-first',controller='ai',health=false,standardAbilities=false,
                    model='prefabs/horizen-sample',position=Vector3.new(50,30,0)},scope))
                await(Time.nextFrame()); await(Time.nextFrame())
                local cam=Camera.create({name='native-camera-test',ucc=true,active=false,
                    viewTypes={'firstPersonCombat','firstPersonFreeLook'}},scope)
                assert(cam.camera:getViewType()=='firstPersonCombat')
                cam.camera:follow(first)
                assert(cam.camera:getTarget()==first and cam.camera:isFirstPerson())
                cam.camera:setFieldOfView(65)
                cam.camera:setViewType('firstPersonFreeLook')
                assert(cam.camera:getViewType()=='firstPersonFreeLook')
                assert(not pcall(function() cam.camera:setPerspective(false) end))
                cam.camera:detach(); assert(cam.camera:getTarget()==nil)
                cam.camera:follow(first)
                Character.destroy(first)
                assert(cam.camera:getTarget()==nil)
                Resources.close(scope)
                assert(not cam:isAlive())
                Log.info('stage9 camera complete')
            end}", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 30;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("stage9 camera complete"));
        }

        [UnityTest]
        public IEnumerator PlayerPossession_TransfersInputBetweenInitializedPlayers()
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
                local scope=Resources.createScope('possession-test')
                local first=await(Character.create({controller='player',input='input/horizen-sample',health=false,
                    standardAbilities=false,model='prefabs/horizen-sample',position=Vector3.new(100,20,0)},scope))
                local second=await(Character.create({controller='player',input='input/horizen-sample',health=false,
                    standardAbilities=false,model='prefabs/horizen-sample',position=Vector3.new(110,20,0)},scope))
                await(Time.nextFrame()); await(Time.nextFrame())
                local cam=Camera.create({ucc=true,playerInput=true,active=false},scope)
                assert(Camera.possess(cam,first) and Camera.getPossessed()==first)
                local firstInput=Input.forCharacter(first)
                local secondInput=Input.forCharacter(second)
                firstInput:setBinding('Gameplay/Jump',0,'<Keyboard>/j')
                assert(secondInput:getBindings('Gameplay/Jump')[1].effectivePath=='<Keyboard>/space')
                Input.overrideMovement(first,0,0.5)
                assert(Camera.possess(cam,second) and Camera.getPossessed()==second)
                assert(cam.camera:getTarget()==second)
                Camera.release(); assert(Camera.getPossessed()==nil and cam.camera:getTarget()==nil)
                Resources.close(scope)
                assert(not firstInput:isAlive() and not secondInput:isAlive())
                Log.info('stage9 possession complete')
            end}", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 30;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("stage9 possession complete"));
        }

        [UnityTest]
        public IEnumerator Animator_UsesAddressableControllerAndClipOverride()
        {
            var log = new TestLog();
            using var game = new GameApplication(log);
            game.BeginStartup();
            game.Start(GameManifest.Load(), @"return {main=function()
                local scope=Resources.createScope('animation-test')
                local entity=Entity.create({name='animation-test'},scope)
                entity:addComponent('animator')
                local animator=Animation.forEntity(entity)
                assert(animator==Animation.forEntity(entity))
                assert(await(animator:setController('animation/horizen-sample-controller')))
                await(Time.nextFrame()); await(Time.nextFrame())
                assert(#animator:getParameters()==3 and #animator:getLayers()==1)
                animator:setParameter('Game_Value',2.5)
                assert(animator:getParameter('Game_Value')==2.5)
                animator:trigger('Game_Pulse'); animator:resetTrigger('Game_Pulse')
                animator:play('Base Layer.Run',0)
                await(Time.nextFrame()); await(Time.nextFrame())
                assert(animator:getState(0).length>0)
                assert(await(animator:overrideClip('Stage9Idle','animation/horizen-sample-run')))
                animator:crossFade('Base Layer.Idle',0.05,0)
                animator:resetController()
                Resources.close(scope)
                assert(not animator:isAlive())
                Log.info('stage9 animation complete')
            end}", "Test", true);
            var deadline = Time.realtimeSinceStartupAsDouble + 30;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("stage9 animation complete"));
        }

        private sealed class TestLog : IGameLog
        {
            internal readonly List<string> Entries = new List<string>();
            internal readonly List<string> Errors = new List<string>();
            public void Info(string message) => Entries.Add(message);
            public void Warning(string message) => Debug.LogWarning(message);
            public void Error(string message) => Errors.Add(message);
        }
    }
}
