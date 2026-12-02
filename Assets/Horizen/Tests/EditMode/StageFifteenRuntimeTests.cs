using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Validates core task catalog initialization, schemas and native graph compilation.</summary>
    public sealed class StageFifteenRuntimeTests
    {
        [Test]
        public void CoreTasks_CompileTypedCatalogAndRejectInvalidOperands()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                assert(#Behavior.getTypes() >= 450)
                local description = Behavior.describeTask('Unity/Math/IntOperator')
                assert(description.output == 'integer' and description.args.a == 'integer')
                assert(Behavior.describeTask('Unity/Transform/GetPosition').args.target == 'entity')
                local graph = Behavior.compile({blackboard={
                    result={type='integer',value=0}, score={type='number',value=2},
                    position={type='vector3',value=Vector3.new(0,0,0)},
                    signal={type='string',value=''}, actors={type='entityList',value={}},
                    transforms={type='transformList',value={}}}, root={type='Composites/Sequence',children={
                    {type='Unity/Math/IntOperator',args={a=2,b=3,operator='add'},output='result'},
                    {type='Unity/Transform/GetPosition',output='position'},
                    {type='Composites/PrioritySelector',scores={{var='score'},1},children={{type='success'},{type='failure'}}},
                    {type='Decorators/TaskGuard',key='work',child={type='success'}},
                    {type='Conditionals/StackedConditional',comparison='all',children={{type='success'},{type='success'}}},
                    {type='Actions/SendEvent',args={name='done',payload='yes'}},
                    {type='Conditionals/HasReceivedEvent',args={name='done'},output='signal'},
                    {type='Unity/SharedVariables/SetSharedGameObjectList',args={value={var='actors'}},output='actors'}
                }}})
                assert(graph.nodeCount >= 12)
                Behavior.release(graph)
                assert(not pcall(Behavior.compile,{root={type='Actions/Reflection/InvokeMethod'}}))
                assert(not pcall(Behavior.compile,{root={type='Unity/Math/IntOperator',args={a=2,b=3,operator='add'}}}))
                assert(not pcall(Behavior.compile,{blackboard={x={type='number',value=0}},root={type='Unity/Math/IntOperator',args={a=2,b=3,operator='add'},output='x'}}))
                assert(not pcall(Behavior.compile,{root={type='Composites/PrioritySelector',scores={1},children={{type='success'},{type='failure'}}}}))
                assert(not pcall(Behavior.compile,{root={type='Decorators/TaskGuard',key='work',maxAccess=0,child={type='success'}}}))
                assert(not pcall(Behavior.compile,{root={type='Unity/Transform/GetParent',output='Self'}}))
            end}", "Test", true);
            for (var i = 0; i < 20 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
