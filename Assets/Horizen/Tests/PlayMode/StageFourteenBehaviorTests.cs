using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using MoonSharp.Interpreter;
using NUnit.Framework;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Qualifies actual BehaviorGraphAgent execution, native blackboard links and independent instances.</summary>
    public sealed class StageFourteenBehaviorTests
    {
        [UnityTest]
        public IEnumerator NativeAgents_CompileExecuteAndReleaseIndependently()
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
            game.Start(GameManifest.Load(), @"local Game={}
                local a,b,first,second,owner,changes
                function Game.main()
                    owner=Resources.createScope('behavior-test')
                    local graph=Behavior.compile({blackboard={score={type='integer',value=1},result={type='integer',value=0}},root={type='sequence',id='sequence',children={
                        {type='condition',variable='score',operator='gt',value=0},
                        {type='waitFrames',id='delay',frames=2},
                        {type='repeat',id='repeat',count=2,child={type='waitFrames',frames=1}},
                        {type='set',id='assign',variable='result',value={var='score'}}
                    }}})
                    a=Entity.create({name='hz-behavior-a'},owner)
                    b=Entity.create({name='hz-behavior-b'},owner)
                    first=Behavior.attach(a,graph,{start=false,blackboard={score=7}},owner)
                    second=Behavior.attach(b,graph,{start=false,blackboard={score=13}},owner)
                    assert(first:get('Self')==a and second:get('Self')==b)
                    assert(first:getStatus()=='Stopped' and first:get('result')==0)
                    assert(Behavior.get(a)==first)
                    assert(not pcall(Behavior.attach,a,graph))
                    assert(not pcall(function() first:set('Self',b) end))
                    assert(not pcall(function() first:set('score',true) end))
                    assert(not pcall(first.get,second,'score'))
                    Behavior.release(graph)
                    changes=0
                    Events.on('behavior.blackboardChanged',function(event) if event.entity==a and event.name=='result' then changes=changes+1 end end,owner)
                    first:start();second:start()
                    for i=1,120 do
                        if first:getStatus()=='Success' and second:getStatus()=='Success' then break end
                        await(Time.nextFrame())
                    end
                    assert(first:getStatus()=='Success' and second:getStatus()=='Success')
                    assert(first:get('result')==7 and second:get('result')==13)
                    assert(first:getNodeStatus('assign')=='Success')
                    first:set('score',19)
                    first:restart()
                    for i=1,120 do
                        if first:getStatus()=='Success' then break end
                        await(Time.nextFrame())
                    end
                    assert(first:get('result')==19 and second:get('result')==13)
                    first:stop();assert(first:getStatus()=='Stopped')
                    Log.info('native graph ready')
                end
                function Game.update()
                    if owner==nil then return end
                    assert(changes>=1)
                    Resources.close(owner);owner=nil
                    assert(not first:isAlive() and not second:isAlive())
                    assert(not pcall(function() first:get('score') end))
                    Log.info('native graph released')
                end
                return Game", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 30;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            var a = GameObject.Find("hz-behavior-a").GetComponent<BehaviorGraphAgent>();
            var b = GameObject.Find("hz-behavior-b").GetComponent<BehaviorGraphAgent>();
            Assert.That(a.Graph, Is.Not.Null);
            Assert.That(b.Graph, Is.Not.SameAs(a.Graph));
            Assert.That(a.Graph.BlackboardReference.GetVariableValue<int>("result", out var result), Is.True);
            Assert.That(result, Is.EqualTo(19));
            game.Dispatch("update", DynValue.NewNumber(Time.deltaTime));
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("native graph released"));
            yield return null;
            Assert.That(a == null && b == null, Is.True);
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
