using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Qualifies team-filtered native perception, noise, scoring and scoped match cleanup.</summary>
    public sealed class PriorityFiveTacticalTests
    {
        [UnityTest]
        public IEnumerator NativeTactics_MatchPerceptionAndScoreLimit()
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
                local owner=Resources.createScope('priority5-match')
                local function npc(name,z)
                    return await(Character.create({name=name,controller='ai',health=true,standardAbilities=false,attributes={{name='Health',maximum=100}},position=Vector3.new(900,900,z)},owner))
                end
                local a=npc('hz-tactical-red',900)
                local ally=npc('hz-tactical-ally',901)
                local b=npc('hz-tactical-blue',905)
                await(Time.nextFrame());await(Time.nextFrame())
                a.health:setFallDamage(false);ally.health:setFallDamage(false);b.health:setFallDamage(false)
                assert(Deathmatch.configure({duration=60,scoreLimit=1,respawnDelay=-1},owner))
                assert(Deathmatch.join(a,'red') and Deathmatch.join(ally,'red') and Deathmatch.join(b,'blue'))
                assert(not pcall(Deathmatch.join,a,'blue'))
                assert(#Deathmatch.getEnemies(a)==1 and Deathmatch.getEnemies(a)[1]==b)
                assert(#Deathmatch.getTeammates(a)==1 and Deathmatch.getTeammates(a)[1]==ally)
                local resource=Entity.create({name='hz-tactical-resource',position=Vector3.new(900,900,904)},owner)
                assert(Deathmatch.registerResource(resource,'ammo'))
                assert(#Deathmatch.getResources('ammo')==1)
                assert(Deathmatch.start())
                assert(Deathmatch.emitNoise(b,30,10))
                local graph=Behavior.compile({blackboard={seen={type='entity'},heard={type='entity'},resource={type='entity'},last={type='vector3',value=Vector3.zero()}},root={type='sequence',children={
                    {type='Movement/AdvancedSight',args={candidates={ally,b},layers=-1,tag='',distance=30,angle=360,mask=0,eye=Vector3.zero(),bone='',twoDimensional=false},output='seen'},
                    {type='Movement/AdvancedHearing',args={candidates={},radius=30,threshold=0,mask=0,occlusion=false},output='heard'},
                    {type='Deathmatch/Actions/Team/RecallPosition',output='last'},
                    {type='Deathmatch/Actions/Team/FindResource',args={kind='ammo'},output='resource'}
                }}},owner)
                local agent=Behavior.attach(a,graph,nil,owner)
                for i=1,120 do if agent:getStatus()=='Success' then break end await(Time.nextFrame()) end
                assert(agent:getStatus()=='Success' and agent:get('seen')==b and agent:get('heard')==b and agent:get('resource')==resource)
                assert(agent:get('last').z>903)
                b.health:setInvincible(false)
                b.health:damage(1000,{attacker=a})
                await(Time.nextFrame());await(Time.nextFrame())
                local result=Deathmatch.getStatus()
                assert(result.state=='finished' and result.winner=='red' and result.scores.red==1)
                assert(result.scores.blue==0)
                Resources.close(owner);assert(Deathmatch.getStatus().state=='idle')
                Log.info('priority5 tactical match verified')
            end}", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 45;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("priority5 tactical match verified"));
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
