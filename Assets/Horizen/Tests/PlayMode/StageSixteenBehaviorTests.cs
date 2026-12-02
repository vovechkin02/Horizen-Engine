using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.AI;

namespace Horizen.Tests
{
    /// <summary>Exercises native tactical tasks, movement cancellation and UCC health.</summary>
    public sealed class StageSixteenBehaviorTests
    {
        [UnityTest]
        public IEnumerator TacticalTasks_ExecutePerceptionMovementAndUcc()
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
                local owner=Resources.createScope('tactical-test')
                local actor=Entity.create({name='hz-tactical-agent',position=Vector3.new(500,500,500)},owner)
                local objective=Entity.create({name='hz-tactical-target',position=Vector3.new(500,500,503)},owner)
                local far=Entity.create({position=Vector3.new(500,500,530)},owner)
                local graph=Behavior.compile({blackboard={candidates={type='entityList',value={far,objective}},
                    result={type='entity'},last={type='vector3',value=Vector3.zero()}},root={type='sequence',children={
                    {type='Movement/WithinDistance',args={candidates={var='candidates'},distance=5,lineOfSight=false,mask=-1},output='result'},
                    {type='Movement/CanSeeObject',args={candidates={var='candidates'},distance=5,angle=90,mask=-1,offset=Vector3.zero()},output='result'},
                    {type='Deathmatch/Conditions/Attack/IsTargetWithinDistance',args={subject={var='result'},distance=5}},
                    {type='Movement/MoveTowards',args={destination=Vector3.new(500,500,503),speed=30,arrival=0.1}},
                    {type='Deathmatch/Actions/Utility/GetLastPosition',args={subject={var='result'},previous=Vector3.zero()},output='last'}
                }}},owner)
                local agent=Behavior.attach(actor,graph,nil,owner)
                for i=1,240 do if agent:getStatus()=='Success' then break end await(Time.nextFrame()) end
                assert(agent:getStatus()=='Success' and agent:get('result')==objective)
                assert(agent:get('last').z==503 and math.abs(actor:getPosition().z-503)<0.15)
                agent:detach(); await(Time.nextFrame()); await(Time.nextFrame())
                local long=Behavior.compile({root={type='Movement/MoveTowards',args={destination=Vector3.new(500,500,600),speed=2,arrival=0.1}}},owner)
                local moving=Behavior.attach(actor,long,nil,owner)
                await(Time.nextFrame()); await(Time.nextFrame()); moving:stop()
                local z=actor:getPosition().z
                await(Time.nextFrame()); await(Time.nextFrame()); assert(actor:getPosition().z==z)
                local npc=await(Character.create({controller='ai',health=true,standardAbilities=false,attributes={{name='Health',maximum=100}},position=Vector3.new(600,600,600)},owner))
                await(Time.nextFrame()); await(Time.nextFrame())
                npc.health:setFallDamage(false)
                local previous=npc.health:get()
                local combat=Behavior.compile({root={type='sequence',children={
                    {type='UCC/IsAlive'}, {type='UCC/Damage',args={amount=5}},
                    {type='UCC/HasTakenDamage'}, {type='UCC/Heal',args={amount=2}}
                }}},owner)
                local combatAgent=Behavior.attach(npc,combat,nil,owner)
                for i=1,120 do if combatAgent:getStatus()=='Success' then break end await(Time.nextFrame()) end
                assert(combatAgent:getStatus()=='Success')
                assert(npc.health:get()<previous)
                Resources.close(owner); assert(not agent:isAlive() and not moving:isAlive() and not combatAgent:isAlive())
                Log.info('native tactical tasks verified')
            end}", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 30;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("native tactical tasks verified"));
            yield return null;
            Assert.That(GameObject.Find("hz-tactical-agent"), Is.Null);
        }

        /// <summary>Builds a temporary native NavMesh, requests a path, and verifies cancellation.</summary>
        [UnityTest]
        public IEnumerator NativeNavigation_SeekCompletesAndStopReleasesPath()
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 65;
            while (EngineBootstrapper.Current == null || EngineBootstrapper.Current.State == GameState.Starting)
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline));
                yield return null;
            }
            Assert.That(EngineBootstrapper.Current.State, Is.EqualTo(GameState.Running));
            Assert.That(NavMesh.GetSettingsCount(), Is.GreaterThan(0));
            var settings = NavMesh.GetSettingsByIndex(0);
            var center = new Vector3(900, 0, 900);
            var sources = new List<NavMeshBuildSource>
            {
                new NavMeshBuildSource { shape = NavMeshBuildSourceShape.Box, size = new Vector3(24, 1, 24), area = 0,
                    transform = Matrix4x4.TRS(center - Vector3.up * 0.5f, Quaternion.identity, Vector3.one) }
            };
            var data = NavMeshBuilder.BuildNavMeshData(settings, sources, new Bounds(Vector3.zero, new Vector3(30, 8, 30)), center, Quaternion.identity);
            Assert.That(data, Is.Not.Null);
            var registration = NavMesh.AddNavMeshData(data);
            GameObject actor = null;
            try
            {
                Assert.That(NavMesh.SamplePosition(center, out var hit, 2, new NavMeshQueryFilter { agentTypeID = settings.agentTypeID, areaMask = NavMesh.AllAreas }), Is.True);
                actor = new GameObject("hz-navigation-agent");
                actor.SetActive(false);
                actor.transform.position = hit.position;
                var native = actor.AddComponent<NavMeshAgent>();
                native.agentTypeID = settings.agentTypeID;
                native.speed = 3;
                actor.SetActive(true);
                Assert.That(native.Warp(hit.position), Is.True);
                var log = new TestLog();
                using var game = new GameApplication(log);
                game.BeginStartup();
                game.Start(GameManifest.Load(), @"return {main=function()
                    local entity=Entity.findByName('hz-navigation-agent')
                    assert(entity)
                    local graph=Behavior.compile({root={type='Movement/Seek',args={destination=Vector3.new(904,0,900),speed=5,arrival=0.2}}})
                    local agent=Behavior.attach(entity,graph)
                    local deadline=Time.getRealtime()+10
                    while agent:getStatus()~='Success' and Time.getRealtime()<deadline do await(Time.nextFrame()) end
                    assert(agent:getStatus()=='Success')
                    agent:detach(); await(Time.nextFrame()); await(Time.nextFrame())
                    local nextGraph=Behavior.compile({root={type='Movement/Seek',args={destination=Vector3.new(892,0,900),speed=1,arrival=0.2}}})
                    local nextAgent=Behavior.attach(entity,nextGraph)
                    await(Time.nextFrame()); await(Time.nextFrame()); nextAgent:stop()
                    Log.info('native navigation verified')
                end}", "Test", true);
                deadline = Time.realtimeSinceStartupAsDouble + 20;
                while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
                {
                    game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                    yield return null;
                }
                Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
                Assert.That(log.Entries, Does.Contain("native navigation verified"));
                Assert.That(native.hasPath, Is.False);
                Assert.That(native.speed, Is.EqualTo(3));
            }
            finally
            {
                if (actor != null) Object.Destroy(actor);
                registration.Remove();
                Object.Destroy(data);
            }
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
