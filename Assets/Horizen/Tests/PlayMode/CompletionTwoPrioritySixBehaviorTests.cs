using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Qualifies native subtree interruption, portable references and server recipe AI.</summary>
    public sealed class CompletionTwoPrioritySixBehaviorTests
    {
        [UnityTest]
        public IEnumerator NestedGuardsAndSubgraphSelectionRestoreStableReferences()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('c2p6-native')
                local actor=Entity.create({name='c2p6-actor'},owner)
                local target=Entity.create({name='c2p6-target'},owner)
                local def={blackboard={choice={type='integer',value=1},ready={type='boolean',value=false},score={type='integer',value=0},target={type='entity'},targets={type='entityList',value={}}},root={type='switchSubgraph',selection={var='choice'},children={{type='waitFrames',id='old',frames=300},{type='reactiveSelector',guards={{all={{var='ready'},{variable='score',operator='ge',value=1}}},true},children={{type='set',variable='score',value=9},{type='waitFrames',id='slow',frames=300}}}}}}
                local graph=Behavior.compile(def,owner)
                local agent=Behavior.attach(actor,graph,nil,owner)
                await(Time.nextFrame());assert(agent:isRunning())
                agent:set('choice',2)
                for i=1,30 do if agent:getNodeStatus('slow')=='Running' then break end await(Time.nextFrame()) end
                assert(agent:isRunning())
                agent:set('score',1);agent:set('ready',true)
                for i=1,60 do if agent:getStatus()=='Success' then break end await(Time.nextFrame()) end
                assert(agent:getStatus()=='Success' and agent:get('score')==9)
                agent:set('target',target);agent:set('targets',{target})
                local checkpoint=Data.decode(Data.encode(agent:checkpoint({objective=target})))
                assert(checkpoint.schema==2 and checkpoint.blackboard.target.value=='objective')
                agent:stop();agent:set('target',nil);agent:set('score',3)
                assert(not pcall(function() agent:restoreCheckpoint(checkpoint,false,{}) end))
                assert(agent:get('score')==3 and agent:get('target')==nil)
                local replacement=Entity.create({name='c2p6-replacement'},owner)
                assert(agent:restoreCheckpoint(checkpoint,false,{objective=replacement}))
                assert(agent:get('target')==replacement and agent:get('targets')[1]==replacement and agent:get('score')==9)
                assert(not pcall(function() agent:checkpoint({}) end))
                Resources.close(owner);assert(not agent:isAlive())
                Log.info('completion2 priority6 verified')
            end}");
        }

        [UnityTest, Explicit("Requires Setup Sample Game, rebuilt Addressables, and an available NGO host port.")]
        public IEnumerator RecipeNpcGraphAndPublicMatchCheckpoint()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('c2p6-server')
                await(Network.registerPrefab('recipe','network/prefabs/recipe-carrier'))
                await(Network.startHost({port=18816,timeout=15}));await(Network.awaitReady())
                local function npc(name,z)
                    local blueprint={schema=1,carrier='recipe',character=Character.makeRecipe({id=name,controller='ai',health=true,standardAbilities=false,position=Vector3.new(20,900,z)})}
                    local carrier=await(Network.Recipes.spawn(blueprint))
                    return carrier,Network.Recipes.getSimulation(carrier)
                end
                local ca,a=npc('c2p6-red',0);local cb,b=npc('c2p6-blue',4)
                assert(Behavior.canAttach(a) and Behavior.canAttach(b) and not Behavior.canAttach(ca))
                assert(Deathmatch.configure({duration=60,scoreLimit=5,respawnDelay=-1},owner))
                assert(Deathmatch.join(a,'red') and Deathmatch.join(b,'blue'))
                Network.Variables.create({name='scoreboard',type='table',value={}})
                assert(Deathmatch.bindScoreboard('scoreboard'));assert(Deathmatch.start())
                local graph=Behavior.compile({blackboard={score={type='integer',value=0}},root={type='set',variable='score',value=7}},owner)
                local agent=Behavior.attach(a,graph,nil,owner)
                assert(agent:getAuthority()=='server')
                for i=1,60 do if agent:getStatus()=='Success' then break end await(Time.nextFrame()) end
                assert(agent:get('score')==7)
                await(Time.wait(0.5));assert(Network.Variables.get('scoreboard').state=='running')
                local match=Data.decode(Data.encode(Deathmatch.checkpoint({red=a,blue=b})))
                assert(match.roster.red.team=='red' and match.state=='running')
                Deathmatch.close();assert(Deathmatch.configure({duration=60,scoreLimit=5,respawnDelay=-1},owner))
                Deathmatch.join(a,'red');Deathmatch.join(b,'blue')
                assert(not pcall(Deathmatch.restoreCheckpoint,match,{red=b,blue=a}))
                assert(Deathmatch.getStatus().state=='configured')
                assert(Deathmatch.restoreCheckpoint(match,{red=a,blue=b}))
                assert(Deathmatch.getPublicStatus().state=='running')
                Network.Recipes.despawn(ca);await(Time.nextFrame());assert(not agent:isAlive())
                assert(await(Network.stop()));Resources.close(owner)
                Log.info('completion2 priority6 verified')
            end}");
        }

        private static IEnumerator Run(string source)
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
            deadline = Time.realtimeSinceStartupAsDouble + 120;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime); yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("completion2 priority6 verified"));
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
