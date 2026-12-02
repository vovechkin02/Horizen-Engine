using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.InputSystem;

namespace Horizen.Tests
{
    /// <summary>Qualifies manual native animation graphs, optional runtime Timeline and articulation links.</summary>
    public sealed class CompletionTwoPrioritySevenGameplayTests
    {
        [UnityTest]
        public IEnumerator StateGraphAndArticulation_ExecuteAndRelease()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('completion2-p7-native')
                local actor=Entity.create({},owner)
                actor:addComponent('animator')
                local machine=await(Animation.createStateGraph(actor,{parameters={moving=false},layers={{initial='idle',states={{name='idle',clip='animation/horizen-sample-idle'},{name='run',clip='animation/horizen-sample-run'}},transitions={{from='idle',to='run',parameter='moving',operator='eq',value=true,duration=0.1}}}}}))
                assert(machine:getState(0)=='idle')
                machine:setParameter('moving',true)
                machine:evaluate(0.05);machine:evaluate(0.05)
                assert(machine:getState(0)=='run')
                assert(not pcall(function() machine:setParameter('moving',1) end))
                machine:close()
                local root=Entity.create({name='Articulation Root'},owner)
                root:setActive(false)
                local base=Physics.createArticulation(root,{immovable=true,gravity=false})
                local link=Entity.create({name='Articulation Link'},owner)
                link:setParent(root,false)
                local arm=Physics.createArticulation(link,{joint='RevoluteJoint',motion='LimitedMotion',gravity=false})
                arm:setDrive({lower=-45,upper=45,stiffness=100,damping=10,force=100,target=20})
                root:setActive(true)
                await(Time.nextFrame())
                assert(type(arm:getJointPosition())=='number')
                Resources.close(owner)
                Log.info('completion2 priority7 verified')
            end}");
        }

        [UnityTest, Explicit("Requires the optional Timeline package and Setup Sample Game Addressables.")]
        public IEnumerator RuntimeTimelineCreatesNativeTrackAndDeferredMarker()
        {
            yield return Run(@"return {main=function()
                assert(Timeline.supportsAuthoring())
                local owner=Resources.createScope('completion2-p7-timeline')
                local target=Entity.create({},owner);target:addComponent('animator')
                local director=Entity.create({},owner)
                local timeline=await(Timeline.author(director,{tracks={{name='Movement',type='animation',clips={{address='animation/horizen-sample-run',start=0,duration=0.1}}}},markers={{name='midpoint',time=0.05}}}))
                assert(#timeline:getOutputs()==1)
                timeline:bind(0,target)
                local count=0
                Events.on('timeline.marker',function(event) if event.name=='midpoint' and event.entity==director then count=count+1 end end,owner)
                timeline:play();timeline:evaluate(0.08)
                await(Time.nextFrame());await(Time.nextFrame())
                assert(count==1)
                timeline:stop();timeline:close();Resources.close(owner)
                Log.info('completion2 priority7 verified')
            end}");
        }

        [UnityTest, Explicit("Requires Setup Sample Game and rebuilt Addressables.")]
        public IEnumerator TwoLocalPlayersKeepIndependentNativeCameraAttachments()
        {
            var firstDevice = InputSystem.AddDevice<Gamepad>(); var secondDevice = InputSystem.AddDevice<Gamepad>();
            try
            {
                yield return Run(@"return {main=function()
                    local owner=Resources.createScope('local-camera-fixture')
                    local function join(id,x)
                        return await(Input.joinLocal({definition={controller='player',input='input/horizen-local-gamepad',health=false,standardAbilities=false,model='prefabs/horizen-sample',position=Vector3.new(x,20,0)},devices={id},scheme='Gamepad'},owner))
                    end
                    local first=join(DEVICE_FIRST,100);local second=join(DEVICE_SECOND,110)
                    local left=Camera.create({ucc=true,playerInput=true,active=false},owner)
                    local right=Camera.create({ucc=true,playerInput=true,active=false},owner)
                    Camera.setLayout({left,right},'horizontal')
                    assert(Camera.possessLocal(left,first) and Camera.possessLocal(right,second))
                    assert(#Camera.getPossessions()==2 and left.camera:getTarget()==first and right.camera:getTarget()==second)
                    assert(#Camera.getRendering()==2 and not pcall(Camera.possessLocal,left,second))
                    Camera.clearLayout();assert(#Camera.getPossessions()==1 and right.camera:getTarget()==nil)
                    Camera.release();assert(#Camera.getPossessions()==0)
                    Resources.close(owner)
                    Log.info('completion2 priority7 verified')
                end}".Replace("DEVICE_FIRST", firstDevice.deviceId.ToString()).Replace("DEVICE_SECOND", secondDevice.deviceId.ToString()));
            }
            finally { InputSystem.RemoveDevice(firstDevice); InputSystem.RemoveDevice(secondDevice); }
        }

        [UnityTest, Explicit("Requires Setup Sample Game and rebuilt Addressables.")]
        public IEnumerator RuntimeBlendTreeAndSphericalDriveUseNativeState()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('blend-articulation')
                local actor=Entity.create({},owner);actor:addComponent('animator')
                local graph=await(Animation.createStateGraph(actor,{parameters={speed=0.25},layers={{initial='move',states={{name='move',blend={parameter='speed',children={{clip='animation/horizen-sample-idle',threshold=0},{clip='animation/horizen-sample-run',threshold=1}}}}}}}}))
                graph:evaluate(0.02)
                local weights=graph:getBlendWeights(0);assert(math.abs(weights[1]-0.75)<0.001 and math.abs(weights[2]-0.25)<0.001)
                graph:setParameter('speed',2);graph:evaluate(0);assert(graph:getBlendWeights(0)[2]==1)
                graph:close()
                local root=Entity.create({},owner);root:setActive(false);Physics.createArticulation(root,{immovable=true,gravity=false})
                local child=Entity.create({},owner);child:setParent(root,false)
                local joint=Physics.createArticulation(child,{joint='SphericalJoint',twist='LimitedMotion',swingY='LimitedMotion',swingZ='LimitedMotion'})
                joint:setDrive('y',{lower=-30,upper=30,stiffness=40,damping=2,force=100,target=10})
                root:setActive(true);await(Time.nextFrame());assert(#joint:getJointPositions()==3)
                Resources.close(owner);Log.info('completion2 priority7 verified')
            end}");
        }

        [UnityTest, Explicit("Requires optional Timeline and sample Addressables.")]
        public IEnumerator TimelineAcceptsAdjacentOverlapsAndRejectsContainedClips()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('timeline-overlap')
                local actor=Entity.create({},owner);actor:addComponent('animator')
                local entity=Entity.create({},owner)
                local first={address='animation/horizen-sample-idle',start=0,duration=0.6,easeIn=0.1}
                local second={address='animation/horizen-sample-run',start=0.4,duration=0.6,easeOut=0.1}
                local spec={tracks={{name='Blend',type='animation',clips={first,second}}}}
                second.duration=0.1;assert(not pcall(Timeline.author,entity,spec));second.duration=0.6
                local timeline=await(Timeline.author(entity,spec));timeline:bind(0,actor);timeline:play();timeline:seek(0.5)
                assert(timeline:getDuration()>=0.99)
                timeline:stop();timeline:close();Resources.close(owner);Log.info('completion2 priority7 verified')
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
            deadline = Time.realtimeSinceStartupAsDouble + 45;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime); yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("completion2 priority7 verified"));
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
