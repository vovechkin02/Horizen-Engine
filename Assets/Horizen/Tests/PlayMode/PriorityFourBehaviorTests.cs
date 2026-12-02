using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Qualifies native completion tasks, graph lifetimes and retained Addressable assets.</summary>
    public sealed class PriorityFourBehaviorTests
    {
        [UnityTest]
        public IEnumerator CompletionTasks_RunAcrossNativeAgents()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('priority4-behavior-test')
                local actor=Entity.create({name='hz-priority4-actor'},owner)
                local child=Entity.create({name='hz-priority4-child'},owner)
                local target=Entity.create({name='hz-priority4-target'},owner)
                actor:addComponent('light')
                local token=Entity.attachScript(actor,'state-test',{})
                local state=Component.getScriptState(token);state.counter=7
                local graph=Behavior.compile({blackboard={value={type='integer',value=0},flag={type='boolean',value=false}},root={type='sequence',children={{type='waitFrames',frames=2},{type='set',variable='flag',value=true}}}},owner)
                local childAgent=Behavior.attach(child,graph,{start=false},owner);Behavior.release(graph)
                Behavior.registerSubgraph('extract',{type='Unity/Vector3/GetXYZ',args={value=Vector3.new(1,2,3)},outputs={x='x',y='y',z='z'}},owner)
                local main=Behavior.compile({blackboard={value={type='integer',value=11},field={type='integer',value=0},intensity={type='number',value=0},x={type='number',value=0},y={type='number',value=0},z={type='number',value=0},component={type='object'},same={type='object'},list={type='objectList',value={}},selected={type='integer',value=0},gate={type='boolean',value=false},child={type='entity',value=child},target={type='entity',value=target}},root={type='sequence',children={
                    {type='Actions/BehaviorTreeReference',name='extract'},
                    {type='Actions/Reflection/SetFieldValue',valueType='integer',args={module='state-test',field='counter',value=9}},
                    {type='Actions/Reflection/GetFieldValue',valueType='integer',args={module='state-test',field='counter'},output='field'},
                    {type='Conditionals/Reflection/CompareFieldValue',valueType='integer',args={module='state-test',field='counter',operator='eq',value=9}},
                    {type='Actions/Reflection/SetPropertyValue',valueType='number',args={member='Light.intensity',value=2}},
                    {type='Actions/Reflection/GetPropertyValue',valueType='number',args={member='Light.intensity'},output='intensity'},
                    {type='Conditionals/Reflection/ComparePropertyValue',valueType='number',args={member='Light.intensity',operator='eq',value=2}},
                    {type='Unity/GameObject/GetComponent',args={component='light'},output='component'},
                    {type='Unity/SharedVariables/SetSharedObject',args={value={var='component'}},output='same'},
                    {type='Unity/SharedVariables/CompareSharedObject',args={a={var='component'},b={var='same'}}},
                    {type='Unity/PlayerPrefs/SetInt',args={key='score',value=41}},
                    {type='Unity/PlayerPrefs/GetInt',args={key='score',default=0},output='value'},
                    {type='Actions/StartBehaviorTree',args={target={var='child'},waitForCompletion=true,synchronizeVariables=true}},
                    {type='Unity/Transform/SetParent',args={target={var='target'},parent={var='child'},worldPositionStays=true}},
                    {type='Unity/GameObject/SetActive',args={target={var='target'},value=false}},
                    {type='Unity/GameObject/SetActive',args={target={var='target'},value=true}},
                    {type='parallelAll',children={
                        {type='Decorators/Interrupt',key='stop-me',child={type='Actions/Idle'}},
                        {type='sequence',children={{type='waitFrames',frames=2},{type='Actions/PerformInterruption',args={key='stop-me',success=true}}}}
                    }},
                    {type='Composites/SelectorEvaluator',children={
                        {type='sequence',children={{type='condition',variable='gate',operator='eq',value=true},{type='set',variable='selected',value=1}}},
                        {type='sequence',children={{type='set',variable='selected',value=2},{type='Actions/Idle'}}}
                    }},
                    {type='Unity/GameObject/DestroyImmediate',args={target={var='target'}}}
                }}},owner)
                local agent=Behavior.attach(actor,main,nil,owner);Behavior.release(main)
                for i=1,240 do if agent:get('selected')==2 then break end await(Time.nextFrame()) end
                assert(agent:get('selected')==2)
                agent:set('gate',true)
                for i=1,120 do if agent:getStatus()=='Success' then break end await(Time.nextFrame()) end
                assert(agent:getStatus()=='Success' and agent:get('selected')==1)
                assert(agent:get('field')==9 and state.counter==9 and agent:get('intensity')==2)
                assert(agent:get('component').entity==actor and agent:get('component').component=='light')
                assert(agent:get('value')==41 and childAgent:get('value')==41 and childAgent:get('flag'))
                assert(agent:get('x')==1 and agent:get('y')==2 and agent:get('z')==3 and not target:isAlive())
                Resources.close(owner);assert(not agent:isAlive() and not childAgent:isAlive())
                Log.info('priority4 complete')
            end}");
        }

        [UnityTest]
        public IEnumerator AssetTasks_UseNativeObjectsAndRetainedLeases()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('priority4-assets')
                local actor=Entity.create({name='hz-priority4-assets'},owner)
                actor:addComponent('audioSource')
                local graph=Behavior.compile({blackboard={spawned={type='entity'}},root={type='sequence',children={
                    {type='Unity/GameObject/Instantiate',args={address='prefabs/horizen-renderer',position=Vector3.new(1,2,3),rotation=Quaternion.identity()},output='spawned'},
                    {type='Unity/Renderer/SetMaterial',args={target={var='spawned'},address='materials/horizen-sample',slot=0}},
                    {type='Unity/Renderer/SetMaterial',args={target={var='spawned'},address='materials/horizen-sample',slot=0}},
                    {type='Unity/AudioSource/SetAudioClip',args={address='audio/horizen-tone'}},
                    {type='Unity/AudioSource/PlayOneShot',args={address='audio/horizen-tone',volume=0.25}}
                }}},owner)
                local agent=Behavior.attach(actor,graph,nil,owner);Behavior.release(graph)
                for i=1,300 do if agent:getStatus()=='Success' then break end await(Time.nextFrame()) end
                assert(agent:getStatus()=='Success')
                local spawned=agent:get('spawned');assert(spawned:isAlive() and spawned:getPosition().x==1)
                agent:detach();assert(spawned:isAlive())
                Resources.close(owner);assert(not spawned:isAlive())
                Log.info('priority4 complete')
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
            var directory = Path.Combine(Path.GetTempPath(), "horizen-priority4-" + Guid.NewGuid().ToString("N"));
            var log = new TestLog();
            try
            {
                using var game = new GameApplication(log, storageRoot: directory);
                game.BeginStartup();
                game.Start(GameManifest.Load(), source, "Test", false);
                deadline = Time.realtimeSinceStartupAsDouble + 45;
                while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
                {
                    game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                    yield return null;
                }
                Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
                Assert.That(log.Entries, Does.Contain("priority4 complete"));
            }
            finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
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
