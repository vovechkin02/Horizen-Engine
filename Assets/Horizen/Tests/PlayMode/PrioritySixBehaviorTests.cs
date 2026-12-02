using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Exercises native graph execution, conditional aborts, checkpoints and native assets.</summary>
    public sealed class PrioritySixBehaviorTests
    {
        [UnityTest]
        public IEnumerator ReactiveSelector_PreemptsAndRestoresPortableCheckpoint()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('priority6-reactive')
                local actor=Entity.create({name='hz-reactive'},owner)
                local graph=Behavior.compile({blackboard={ready={type='boolean',value=false},score={type='integer',value=0}},root={type='reactiveSelector',abort='both',guards={{var='ready'},true},children={{type='set',variable='score',value=9},{type='waitFrames',id='slow',frames=200}}}},owner)
                local agent=Behavior.attach(actor,graph,nil,owner)
                await(Time.nextFrame());assert(agent:isRunning())
                agent:set('ready',true)
                for i=1,60 do if agent:getStatus()=='Success' then break end await(Time.nextFrame()) end
                assert(agent:getStatus()=='Success' and agent:get('score')==9)
                local checkpoint=Data.decode(Data.encode(agent:checkpoint()))
                agent:stop();agent:set('score',5)
                local malformed=Data.copy(checkpoint);malformed.blackboard.score.value='bad'
                assert(not pcall(function() agent:restoreCheckpoint(malformed) end));assert(agent:get('score')==5)
                assert(agent:restoreCheckpoint(checkpoint));assert(agent:get('score')==9 and agent:get('ready'))
                checkpoint.graph='wrong';assert(not pcall(function() agent:restoreCheckpoint(checkpoint) end))
                Resources.close(owner);assert(not agent:isAlive())
                Log.info('priority6 verified')
            end}");
        }

        [UnityTest, Explicit("Requires Horizen > Setup Sample Game and a rebuilt Addressables catalog.")]
        public IEnumerator NativeAssets_SwapRunningSubgraphAndReceiveEvent()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('priority6-native')
                local slow=await(Behavior.loadGraph('behavior/priority6-slow',owner))
                local fast=await(Behavior.loadGraph('behavior/priority6-fast',owner))
                assert(Behavior.getGraphInfo(slow).authored)
                local graph=Behavior.compile({blackboard={score={type='integer',value=0}},root={type='nativeSubgraph',id='slot',bindings={score='score'}}},owner)
                local actor=Entity.create({name='hz-native-subgraph'},owner)
                local agent=Behavior.attach(actor,graph,{start=false},owner)
                assert(await(agent:setSubgraph('slot',slow)));agent:start();await(Time.nextFrame())
                assert(agent:isRunning());assert(await(agent:setSubgraph('slot',fast)))
                Behavior.release(slow);Behavior.release(fast)
                for i=1,60 do if agent:getStatus()=='Success' then break end await(Time.nextFrame()) end
                assert(agent:getStatus()=='Success' and agent:get('score')==22)
                local channel=await(Behavior.loadChannel('behavior/priority6-channel',owner))
                assert(channel:getTypes()[1]=='string')
                Behavior.registerEvent('Lua/NativeChannelTest',{run=function(ctx) ctx:set('message',Data.decode(ctx.signal)[1]);return true end},owner)
                local listener=Behavior.compile({blackboard={message={type='string',value=''}},root={type='Lua/NativeChannelTest',event='native-text'}},owner)
                local receiver=Entity.create({name='hz-channel'},owner)
                local receiverAgent=Behavior.attach(receiver,listener,nil,owner)
                local binding=channel:bind(receiver,'native-text')
                assert(not pcall(function() channel:send({42}) end));assert(channel:send({'hello'}))
                for i=1,120 do if receiverAgent:getStatus()=='Success' then break end await(Time.nextFrame()) end
                assert(receiverAgent:getStatus()=='Success' and receiverAgent:get('message')=='hello')
                binding:release();channel:release();Resources.close(owner)
                Log.info('priority6 verified')
            end}");
        }

        [UnityTest, Explicit("Requires the Priority 6 native graph fixtures and Unity Behavior serializer qualification.")]
        public IEnumerator AuthoredGraph_OpaqueNativeStateRestoration()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('priority6-native-state')
                local graph=await(Behavior.loadGraph('behavior/priority6-slow',owner))
                local actor=Entity.create({name='hz-native-state'},owner)
                local agent=Behavior.attach(actor,graph,nil,owner)
                await(Time.nextFrame());assert(agent:isRunning())
                local state=agent:captureNativeState();agent:stop()
                assert(not pcall(function() agent:restoreNativeState({status='Running'}) end))
                assert(agent:restoreNativeState(state));assert(agent:isRunning())
                assert(not pcall(function() agent:restoreNativeState(state) end))
                for i=1,240 do if agent:getStatus()=='Success' then break end await(Time.nextFrame()) end
                assert(agent:getStatus()=='Success' and agent:get('score')==11)
                Resources.close(owner);Log.info('priority6 verified')
            end}");
        }

        [UnityTest, Explicit("Requires a prepared server-owned NPC prefab at network/prefabs/stage12-character.")]
        public IEnumerator ServerNpc_ControlsSameSessionGraphAndRejectsNativeAssets()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('priority6-server')
                await(Network.registerPrefab('npc','network/prefabs/stage12-character'))
                await(Network.startHost({port=18796,timeout=15}));await(Network.awaitReady())
                local a=Network.Characters.spawn('npc',{position=Vector3.new(0,1,0)})
                local b=Network.Characters.spawn('npc',{position=Vector3.new(3,1,0)})
                for i=1,180 do if Behavior.canAttach(a) and Behavior.canAttach(b) then break end await(Time.nextFrame()) end
                assert(Behavior.canAttach(a) and Behavior.canAttach(b))
                local native=Behavior.compile({root={type='nativeSubgraph',id='slot'}},owner)
                assert(not pcall(Behavior.attach,a,native))
                local target=Behavior.compile({blackboard={score={type='integer',value=0}},root={type='waitFrames',frames=2}},owner)
                local child=Behavior.attach(b,target,{start=false},owner)
                local parent=Behavior.compile({blackboard={score={type='integer',value=7},other={type='entity',value=b}},root={type='Actions/StartBehaviorTree',args={target={var='other'},waitForCompletion=true,synchronizeVariables=true}}},owner)
                local agent=Behavior.attach(a,parent,nil,owner)
                for i=1,180 do if agent:getStatus()=='Success' then break end await(Time.nextFrame()) end
                assert(agent:getStatus()=='Success' and child:getStatus()=='Success' and child:get('score')==7)
                Network.despawn(b);await(Time.nextFrame());assert(not child:isAlive())
                assert(await(Network.stop()));Resources.close(owner)
                Log.info('priority6 verified')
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
            deadline = Time.realtimeSinceStartupAsDouble + 50;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("priority6 verified"));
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
