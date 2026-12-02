using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Qualifies native health, attributes, deferred events and stale receivers in Play Mode.</summary>
    public sealed class CharacterHealthTests
    {
        [UnityTest]
        public IEnumerator Health_ShieldDamageHealingAndRespawn()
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
                local scope=Resources.createScope('health-tests')
                local c=await(Character.create({controller='ai',health=true,standardAbilities=false,
                  attributes={{name='Health',maximum=100},{name='Shield',maximum=25},{name='Energy',maximum=60}},
                  shieldAttribute='Shield',position=Vector3.new(0,15,0)},scope))
                await(Time.nextFrame()); await(Time.nextFrame())
                local h=c.health; local a=c.attributes
                assert(h:isAvailable() and h:isAlive() and h:getMaximum()==100 and h:getShieldMaximum()==25)
                h:setFallDamage(false); c.respawn:configure(false,0,0)
                local damaged,healed,changed,dead,respawned=0,0,0,0,0
                c:on('damage',function(e) damaged=damaged+1 end)
                c:on('heal',function(e) healed=healed+1 end)
                c:on('attributeChanged',function(e) changed=changed+1 end)
                c:on('death',function(e) dead=dead+1 end)
                c:on('respawn',function(e) respawned=respawned+1 end)
                h:damage(30); assert(h:getShield()==0 and h:get()==95)
                assert(h:heal(15)); assert(h:get()==100 and h:getShield()==10)
                h:setInvincible(true); h:damage(10); assert(h:get()==100 and h:getShield()==10)
                h:setInvincible(false)
                assert(a:adjust('Energy',-15)==45)
                assert(a:adjust('Energy',100)==60)
                assert(not pcall(function() a:set('Health',0) end))
                assert(not pcall(function() h:damage(-10) end))
                assert(not pcall(function() h.damage({},10) end))
                assert(not pcall(function() c.combat:getActions(0) end))
                h:kill(); assert(not h:isAlive()); assert(not h:heal(10))
                await(Time.nextFrame()); await(Time.nextFrame())
                assert(damaged>=1 and healed>=1 and changed>=1 and dead==1)
                c.respawn:now(Vector3.new(0,15,0)); await(Time.nextFrame()); await(Time.nextFrame())
                assert(h:isAlive() and respawned==1)
                Resources.close(scope)
                assert(not pcall(function() h:get() end))
                Log.info('stage8 health complete')
            end}", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 30;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("stage8 health complete"));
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
