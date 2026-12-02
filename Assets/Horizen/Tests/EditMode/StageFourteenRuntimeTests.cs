using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Exercises the actual native graph compiler, schema and handle validation.</summary>
    public sealed class StageFourteenRuntimeTests
    {
        [Test]
        public void Compiler_ValidatesTypesTopologyAndScopes()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local scope=Resources.createScope('native-graphs')
                local source={name='test',blackboard={score={type='integer',value=0},flag={type='boolean',value=false}},
                    root={type='sequence',children={
                      {type='selector',children={{type='failure'},{type='success'}}},
                      {type='parallelAll',children={{type='wait',seconds=0.1},{type='waitFrames',frames=1}}},
                      {type='parallelAny',children={{type='success'},{type='failure'}}},
                      {type='parallelAnySuccess',children={{type='success'},{type='failure'}}},
                      {type='random',children={{type='success'}}},
                      {type='inverter',child={type='failure'}},
                      {type='succeeder',child={type='failure'}},
                      {type='repeat',count=2,child={type='success'}},
                      {type='timeout',seconds=1,child={type='waitRange',min=0,max=0.1}},
                      {type='cooldown',seconds=1,child={type='success'}},
                      {type='set',variable='score',value=1},
                      {type='condition',variable='score',operator='gt',value=0},
                      {type='log',message='compile only'}
                    }}}
                local graph=Behavior.compile(source,scope)
                assert(graph.nodeCount>20 and #Behavior.getTypes()>=19)
                assert(not pcall(Behavior.release,{}))
                assert(not pcall(Behavior.compile,{root={type='System.IO.File'}}))
                assert(not pcall(Behavior.compile,{root={type='sequence',children={}}}))
                assert(not pcall(Behavior.compile,{root={type='wait',seconds=-1}}))
                assert(not pcall(Behavior.compile,{root={type='wait',seconds={var='missing'}}}))
                assert(not pcall(Behavior.compile,{blackboard={Self={type='boolean',value=true}},root={type='success'}}))
                assert(not pcall(Behavior.compile,{blackboard={flag={type='boolean',value=true}},root={type='set',variable='flag',value=1}}))
                assert(not pcall(Behavior.compile,{blackboard={flag={type='boolean',value=true}},root={type='condition',variable='flag',operator='gt',value=true}}))
                assert(not pcall(Behavior.compile,{root={type='set',variable='Self'}}))
                local cycle={type='inverter'};cycle.child=cycle
                assert(not pcall(Behavior.compile,{root=cycle}))
                local leaf={type='success'}
                assert(not pcall(Behavior.compile,{root={type='sequence',children={leaf,leaf}}}))
                assert(not pcall(Behavior.compile,{root={type='sequence',children={{type='success',id='x'},{type='success',id='x'}}}}))
                assert(not pcall(Behavior.compile,{root=setmetatable({type='success'},{})}))
                Resources.close(scope)
                assert(not pcall(Behavior.release,graph))
                local next=Behavior.compile({root={type='success'}})
                Behavior.release(next)
                assert(not pcall(Behavior.release,next))
            end}", "Test", true);
            for (var i = 0; i < 10 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
