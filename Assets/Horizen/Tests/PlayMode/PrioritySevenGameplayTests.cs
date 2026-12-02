using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Qualifies independent physics worlds and native Playables resource lifetimes.</summary>
    public sealed class PrioritySevenGameplayTests
    {
        [UnityTest]
        public IEnumerator IsolatedPhysicsAndPlayables_ExecuteAndRelease()
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 65;
            while (EngineBootstrapper.Current == null || EngineBootstrapper.Current.State == GameState.Starting)
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline)); yield return null;
            }
            Assert.That(EngineBootstrapper.Current.State, Is.EqualTo(GameState.Running));
            var log = new TestLog();
            using var game = new GameApplication(log);
            game.BeginStartup();
            game.Start(GameManifest.Load(), @"return {main=function()
                local owner=Resources.createScope('priority7-native')
                local world=Physics.createWorld('2D',owner)
                assert(Physics.hasLocalWorlds())
                local actor=world.createEntity('hz-priority7-body')
                local body=Physics2D.createBody(actor,{gravityScale=0})
                Physics2D.addCollider(actor,'box',{size={x=1,y=1}})
                body:setVelocity({x=2,y=0})
                world.step(0.02)
                assert(body:getPosition().x>0)
                assert(#world.overlapCircle({x=0,y=0},2)>=1)
                world.close()
                assert(not actor:isAlive())
                for i=1,120 do if not Physics.hasLocalWorlds() then break end await(Time.nextFrame()) end
                assert(not Physics.hasLocalWorlds())
                local anim=Entity.create({name='hz-priority7-animator'},owner)
                anim:addComponent('animator')
                local mixer=await(Animation.createMixer(anim,{clips={'animation/horizen-sample-idle','animation/horizen-sample-run'},manual=true}))
                mixer:setWeight(0,0.25); mixer:setWeight(1,0.75)
                assert(math.abs(mixer:getWeight(1)-0.75)<0.001)
                mixer:play(); mixer:evaluate(0.02); mixer:pause()
                mixer:close()
                assert(not pcall(function() mixer:getWeight(1) end))
                local fixture=Entity.create({name='hz-priority7-director'},owner)
                local timeline=await(Timeline.create(fixture,'timeline/horizen-sample'))
                timeline:play(); timeline:seek(0.5); timeline:evaluate(0.02)
                assert(timeline:getTime()>=0.5)
                timeline:stop(); timeline:close()
                Resources.close(owner)
                Log.info('priority7 native gameplay complete')
            end}", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 30;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime); yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("priority7 native gameplay complete"));
            yield return null;
            Assert.That(GameObject.Find("hz-priority7-director"), Is.Null);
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
