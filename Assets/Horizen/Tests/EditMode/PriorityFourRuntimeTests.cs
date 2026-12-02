using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Compiles all 45 newly mapped source tasks and exercises schema rejection.</summary>
    public sealed class PriorityFourRuntimeTests
    {
        [Test]
        public void CompletionCatalog_CompilesEveryPreviouslyOutstandingPath()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            var manifest = GameManifest.Parse(GameManifestTests.ValidJson.Replace("10000", "100000"));
            game.Start(manifest, @"return {main=function()
                local variables={n={type='number',value=0},i={type='integer',value=0},s={type='string',value=''},b={type='boolean',value=false},x={type='number',value=0},y={type='number',value=0},z={type='number',value=0},obj={type='object'},objs={type='objectList',value={}},entity={type='entity'}}
                local paths={}
                for _,name in ipairs(Behavior.getTypes()) do paths[name]=true end
                local function leaf(name,args,output,valueType,outputs)
                    return {type=name,args=args,output=output,valueType=valueType,outputs=outputs}
                end
                local function check(spec)
                    assert(paths[spec.type],spec.type)
                    local graph=Behavior.compile({blackboard=variables,root=spec})
                    assert(graph.nodeCount>=1); Behavior.release(graph)
                end
                Behavior.registerSubgraph('testRoot',{type='success'})
                check({type='Actions/BehaviorTreeReference',name='testRoot'})
                check(leaf('Actions/PerformInterruption',{key='guard',success=true}))
                check(leaf('Actions/Reflection/GetFieldValue',{module='test',field='count'},'i','integer'))
                check(leaf('Actions/Reflection/GetPropertyValue',{member='Light.intensity'},'n','number'))
                check(leaf('Actions/Reflection/InvokeMethod',{member='AudioSource.Play'}))
                check(leaf('Actions/Reflection/SetFieldValue',{module='test',field='count',value=2},nil,'integer'))
                check(leaf('Actions/Reflection/SetPropertyValue',{member='Light.intensity',value=2},nil,'number'))
                check(leaf('Actions/RestartBehaviorTree'))
                check(leaf('Actions/StartBehaviorTree',{waitForCompletion=false,synchronizeVariables=false}))
                check(leaf('Actions/StopBehaviorTree'))
                check({type='Composites/SelectorEvaluator',children={{type='failure'},{type='success'}}})
                check(leaf('Conditionals/Reflection/CompareFieldValue',{module='test',field='count',value=2,operator='eq'},nil,'integer'))
                check(leaf('Conditionals/Reflection/ComparePropertyValue',{member='Light.intensity',value=2,operator='eq'},nil,'number'))
                check({type='Decorators/Interrupt',key='guard',child={type='success'}})
                check(leaf('Unity/Animation/GetAnimatePhysics',nil,'b'))
                check(leaf('Unity/Animation/SetAnimatePhysics',{value=true}))
                check(leaf('Unity/Animator/MatchTarget',{position=Vector3.zero(),rotation=Quaternion.identity(),bodyPart='Root',positionWeight=Vector3.new(1,1,1),rotationWeight=1,start=0.1,['end']=0.9}))
                check(leaf('Unity/AudioSource/PlayOneShot',{address='audio/test',volume=1}))
                check(leaf('Unity/AudioSource/SetAudioClip',{address='audio/test'}))
                check(leaf('Unity/GameObject/Destroy'))
                check(leaf('Unity/GameObject/DestroyImmediate'))
                check(leaf('Unity/GameObject/GetComponent',{component='transform'},'obj'))
                check(leaf('Unity/GameObject/Instantiate',{address='prefabs/test',position=Vector3.zero(),rotation=Quaternion.identity()},'entity'))
                check(leaf('Unity/GameObject/SendMessage',{name='test',payload='hello'}))
                check(leaf('Unity/GameObject/SetActive',{value=true}))
                check(leaf('Unity/Light/SetCookie',{address='textures/test'}))
                check(leaf('Unity/PlayerPrefs/DeleteAll'))
                check(leaf('Unity/PlayerPrefs/DeleteKey',{key='test'}))
                check(leaf('Unity/PlayerPrefs/HasKey',{key='test'}))
                check(leaf('Unity/PlayerPrefs/Save'))
                for _,v in ipairs({{'Float','n',0.5},{'Int','i',1},{'String','s','value'}}) do
                    check(leaf('Unity/PlayerPrefs/Get'..v[1],{key='test',default=v[3]},v[2]))
                    check(leaf('Unity/PlayerPrefs/Set'..v[1],{key='test',value=v[3]}))
                end
                check(leaf('Unity/Renderer/SetMaterial',{address='materials/test',slot=0}))
                check(leaf('Unity/SharedVariables/CompareSharedObject',{a={var='obj'},b={var='obj'}}))
                check(leaf('Unity/SharedVariables/CompareSharedObjectList',{a={var='objs'},b={var='objs'}}))
                check(leaf('Unity/SharedVariables/SetSharedObject',{value={var='obj'}},'obj'))
                check(leaf('Unity/SharedVariables/SetSharedObjectList',{value={var='objs'}},'objs'))
                check(leaf('Unity/Time/SetTimeScale',{value=1}))
                check(leaf('Unity/Transform/SetParent',{parent={var='entity'},worldPositionStays=true}))
                check(leaf('Unity/Vector2/GetXY',{value={x=1,y=2}},nil,nil,{x='x',y='y'}))
                check(leaf('Unity/Vector3/GetXYZ',{value=Vector3.new(1,2,3)},nil,nil,{x='x',y='y',z='z'}))
                local function invalid(spec) assert(not pcall(Behavior.compile,{blackboard=variables,root=spec})) end
                invalid(leaf('Actions/Reflection/GetPropertyValue',{member='System.IO.File'},'s','string'))
                invalid(leaf('Actions/Reflection/SetPropertyValue',{member='GameObject.activeSelf',value=true},nil,'boolean'))
                invalid(leaf('Actions/Reflection/InvokeMethod',{member='Application.Quit'}))
                invalid(leaf('Actions/Reflection/GetPropertyValue',{member='Light.intensity'},'i','integer'))
                invalid(leaf('Unity/Vector3/GetXYZ',{value=Vector3.zero()},nil,nil,{x='x',y='x',z='z'}))
                Behavior.registerSubgraph('cycle',{type='Actions/BehaviorTreeReference',name='cycle'})
                invalid({type='Actions/BehaviorTreeReference',name='cycle'})
                assert(Behavior.unregisterSubgraph('cycle'))
                assert(Behavior.unregisterSubgraph('testRoot'))
                invalid({type='Actions/BehaviorTreeReference',name='testRoot'})
                assert(Behavior.getAccessors().properties['Light.intensity']=='number')
                assert(Behavior.describeTask('Unity/Vector3/GetXYZ').outputs.z=='number')
                assert(Behavior.describeTask('Actions/Reflection/GetFieldValue').requiresValueType)
            end}", "Test", true);
            for (var i = 0; i < 20 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }

        [Test]
        public void Manifest_AcceptsPriorityThree()
        {
            Assert.DoesNotThrow(() => GameManifest.Parse(GameManifestTests.ValidJson.Replace("0.1.0", "0.19.3")));
        }
    }
}
