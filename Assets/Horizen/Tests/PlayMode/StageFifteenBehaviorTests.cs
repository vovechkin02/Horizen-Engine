using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Exercises real Unity Behavior execution of converted core tasks.</summary>
    public sealed class StageFifteenBehaviorTests
    {
        [UnityTest]
        public IEnumerator NativeCoreTasks_ExecuteFlowAndTypedOperands()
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
                local owner=Resources.createScope('core-behavior-test')
                local actor=Entity.create({name='hz-core-agent'},owner)
                local graph=Behavior.compile({blackboard={
                    result={type='integer',value=0}, flag={type='boolean',value=false},
                    payload={type='string',value=''}, selected={type='integer',value=0},
                    position={type='vector3',value=Vector3.new(0,0,0)}},root={type='sequence',children={
                    {type='Unity/Math/IntOperator',args={a=4,b=5,operator='multiply'},output='result'},
                    {type='Composites/PrioritySelector',scores={1,10},children={
                      {type='set',variable='selected',value=1},{type='set',variable='selected',value=2}}},
                    {type='Composites/RandomSequence',seed=9,children={
                      {type='set',variable='flag',value=true},
                      {type='Unity/Transform/SetPosition',args={value=Vector3.new(4,5,6)}}}},
                    {type='Unity/Transform/GetPosition',output='position'},
                    {type='Decorators/TaskGuard',key='work',child={type='waitFrames',frames=2}},
                    {type='Actions/SendEvent',args={name='ready',payload='native'}},
                    {type='Conditionals/HasReceivedEvent',args={name='ready'},output='payload'},
                    {type='Decorators/ConditionalEvaluator',variable='flag',operator='eq',value=true,reevaluate=true,child={type='success'}}
                }}},owner)
                local agent=Behavior.attach(actor,graph,nil,owner)
                Behavior.release(graph)
                for i=1,120 do if agent:getStatus()=='Success' then break end await(Time.nextFrame()) end
                assert(agent:getStatus()=='Success')
                assert(agent:get('result')==20 and agent:get('selected')==2 and agent:get('flag'))
                assert(agent:get('position').x==4 and agent:get('payload')=='native')
                agent:stop()
                Resources.close(owner)
                assert(not agent:isAlive())
                Log.info('native core behavior tasks verified')
            end}", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 30;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("native core behavior tasks verified"));
            yield return null;
            Assert.That(GameObject.Find("hz-core-agent"), Is.Null);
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
