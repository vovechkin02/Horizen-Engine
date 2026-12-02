using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Qualifies prerequisite invalidation, deferred topology replacement and server recipe authority.</summary>
    public sealed class CompletionThreePrioritySixBehaviorTests
    {
        [UnityTest]
        public IEnumerator NativeGuardAbortsSequenceAndReplacementPreservesBlackboard()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('c3p6')
                local actor=Entity.create({name='AI'},owner)
                local target=Entity.create({name='Target',position=Vector3.new(2,0,0)},owner)
                local board={target={type='entity'},targets={type='entityList',value={}},score={type='integer',value=1}}
                local graph=Behavior.compile({blackboard=board,root={type='reactiveSequence',guards={{predicate='withinDistance',target={var='target'},range=5},true},children={{type='set',variable='score',value=7},{type='waitFrames',id='waiting',frames=300}}}},owner)
                local agent=Behavior.attach(actor,graph,{blackboard={target=target,targets={target}}},owner)
                for i=1,20 do if agent:get('score')==7 then break end await(Time.nextFrame()) end
                assert(agent:get('score')==7 and agent:isRunning())
                target:setPosition(Vector3.new(50,0,0))
                for i=1,30 do if agent:getStatus()=='Failure' then break end await(Time.nextFrame()) end
                assert(agent:getStatus()=='Failure')
                local invalid={blackboard={score={type='number',value=0}},root={type='success'}}
                assert(not pcall(Behavior.replace,actor,invalid,{preserve='exact'}))
                assert(agent:isAlive() and agent:get('score')==7)
                local definition={blackboard=board,root={type='sequence',children={{type='set',variable='score',value=9},{type='waitFrames',frames=300}}}}
                local pending=Behavior.replace(actor,definition,{preserve='exact',start=true})
                assert(not pcall(Behavior.replace,actor,definition))
                local replacement=await(pending)
                assert(not agent:isAlive() and replacement:isAlive() and Behavior.get(actor)==replacement)
                assert(replacement:get('target')==target and replacement:get('targets')[1]==target)
                for i=1,30 do if replacement:get('score')==9 then break end await(Time.nextFrame()) end
                assert(replacement:get('score')==9)
                Resources.close(owner);assert(not replacement:isAlive())
                Log.info('completion3 priority6 verified')
            end}");
        }

        [UnityTest]
        public IEnumerator MixedAbortModesPromoteOnlyAuthorizedBranch()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('c3p6-mixed')
                local actor=Entity.create({},owner)
                local graph=Behavior.compile({blackboard={first={type='boolean',value=false},second={type='boolean',value=false},chosen={type='integer',value=0}},root={type='reactiveSelector',guards={{var='first'},{var='second'},true},branchAborts={'none','lowerPriority','none'},children={{type='set',variable='chosen',value=1},{type='set',variable='chosen',value=2},{type='waitFrames',frames=300}}}},owner)
                local agent=Behavior.attach(actor,graph,nil,owner)
                await(Time.nextFrame());agent:set('first',true)
                await(Time.nextFrame());await(Time.nextFrame());assert(agent:isRunning() and agent:get('chosen')==0)
                agent:set('second',true)
                for i=1,30 do if agent:getStatus()=='Success' then break end await(Time.nextFrame()) end
                assert(agent:getStatus()=='Success' and agent:get('chosen')==2)
                Resources.close(owner)
                Log.info('completion3 priority6 verified')
            end}");
        }

        [UnityTest, Explicit("Requires Setup Sample Game, rebuilt Addressables and an available NGO host port.")]
        public IEnumerator RecipeNpcReplacementAndHistoricalNoiseMemory()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('c3p6-server')
                await(Network.registerPrefab('recipe','network/prefabs/recipe-carrier'))
                await(Network.startHost({port=18826,timeout=15}));await(Network.awaitReady())
                local function spawn(z)
                    return await(Network.Recipes.spawn({schema=1,carrier='recipe',character=Character.makeRecipe({controller='ai',health=true,standardAbilities=false,position=Vector3.new(20,900,z)})}))
                end
                local ac,bc=spawn(0),spawn(4)
                local a,b=Network.Recipes.getSimulation(ac),Network.Recipes.getSimulation(bc)
                Deathmatch.configure({duration=60,scoreLimit=5,respawnDelay=-1},owner)
                Deathmatch.join(a,'red');Deathmatch.join(b,'blue');Deathmatch.start()
                local oldPosition=b:getPosition()
                assert(Deathmatch.emitNoise(b,15,10))
                Network.Characters.teleport(bc,Vector3.new(20,900,100))
                local board={target={type='entity'},candidates={type='entityList',value={}}}
                local definition={blackboard=board,root={type='Movement/AdvancedHearing',args={candidates={var='candidates'},radius=15,threshold=0,mask=-1,occlusion=false},output='target'}}
                local agent=Behavior.attach(a,Behavior.compile(definition,owner),{blackboard={candidates={b}}},owner)
                for i=1,30 do if agent:getStatus()=='Success' then break end await(Time.nextFrame()) end
                assert(agent:getStatus()=='Success' and agent:get('target')==b)
                local point=Deathmatch.getLastKnownPosition(a,b)
                assert(point and math.abs(point.z-oldPosition.z)<0.1)
                local replacement=await(Behavior.replace(a,{blackboard=board,root={type='waitFrames',frames=300}},{preserve='exact',start=true}))
                assert(replacement:getAuthority()=='server' and replacement:get('target')==b and not agent:isAlive())
                Network.Recipes.despawn(ac);Network.Recipes.despawn(bc);await(Time.nextFrame())
                assert(not replacement:isAlive());Deathmatch.close();assert(await(Network.stop()));Resources.close(owner)
                Log.info('completion3 priority6 verified')
            end}");
        }

        private static IEnumerator Run(string source)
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
            game.Start(GameManifest.Load(), source, "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 120;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("completion3 priority6 verified"));
        }

        private sealed class TestLog : IGameLog
        {
            internal readonly List<string> Entries = new List<string>();
            internal readonly List<string> Errors = new List<string>();
            public void Info(string value) => Entries.Add(value);
            public void Warning(string value) { }
            public void Error(string value) => Errors.Add(value);
        }
    }
}
