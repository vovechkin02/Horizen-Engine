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
    /// <summary>Exercises deferred callbacks from Unity's real 3D physics engine.</summary>
    public sealed class EntityPhysicsTests
    {
        [UnityTest]
        public IEnumerator TriggerCallbacks_ReceiveEntityAndStopAfterDestruction()
        {
            var log = new TestLog();
            using var game = new GameApplication(log);
            var manifest = GameManifest.Parse(@"{""schemaVersion"":1,""id"":""physics.test"",""name"":""Physics Test"",""version"":""1"",""engineVersion"":""0.3.0"",""scripts"":{""entryPoint"":""scripts/main"",""entryFunction"":""main""},""settings"":{""targetFrameRate"":60,""fixedTimeStep"":0.02,""instructionBudget"":100000,""startupTimeoutSeconds"":60}}");
            game.BeginStartup();
            game.Start(manifest, @"return {main = function()
                local trigger = Entity.create({name = 'hz-trigger', position = Vector3.new(100, 100, 100)})
                trigger:addComponent('boxCollider'):setTrigger(true)
                Entity.attachScript(trigger, 'trigger', {onTriggerEnter = function(self, other)
                    if other ~= nil and other:getName() == 'hz-body' then
                        Log.info('entered'); self.entity:destroy()
                    end
                end, onDestroy = function() Log.info('destroyed') end})
                local body = Entity.create({name = 'hz-body', position = Vector3.new(100, 100, 100)})
                body:addComponent('boxCollider')
                body:addComponent('rigidbody'):setProperty('useGravity', false)
            end}", "Test", true);
            game.Dispatch("update", DynValue.NewNumber(0));
            Physics.SyncTransforms();
            var deadline = Time.realtimeSinceStartupAsDouble + 5;
            while (!log.Entries.Contains("destroyed") && Time.realtimeSinceStartupAsDouble < deadline)
            {
                yield return new WaitForFixedUpdate();
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                game.Dispatch("update", DynValue.NewNumber(Time.deltaTime));
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Is.EqualTo(new[] { "entered", "destroyed" }));
            yield return null;
            Assert.That(GameObject.Find("hz-trigger"), Is.Null);
        }

        [UnityTest]
        public IEnumerator AddressableEntity_DestroyReleasesInstance()
        {
            var log = new TestLog();
            using var game = new GameApplication(log);
            var manifest = GameManifest.Load();
            game.BeginStartup();
            game.Start(manifest, @"local e
                return {main = function()
                    e = await(Entity.spawn('prefabs/horizen-sample', {name = 'hz-instance-test'}))
                end, update = function() if e:isAlive() then e:destroy() end end}", "Test", true);
            var deadline = Time.realtimeSinceStartupAsDouble + 20;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            var instance = GameObject.Find("hz-instance-test");
            Assert.That(instance != null, Is.True);
            game.Dispatch("update", DynValue.NewNumber(0));
            game.Dispatch("update", DynValue.NewNumber(0));
            yield return null;
            Assert.That(instance == null, Is.True);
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
