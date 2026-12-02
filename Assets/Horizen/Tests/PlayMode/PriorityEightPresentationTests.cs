using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Exercises real UI/compute assets, audio scheduling and native particle configuration.</summary>
    public sealed class PriorityEightPresentationTests
    {
        [UnityTest]
        public IEnumerator UiTemplatesAudioAndParticles_ReleaseOwnedResources()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("Requires a graphical player.");
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('p8-presentation')
                local doc=UI.createTree(owner)
                local root=doc:root()
                local clone=await(root:cloneTemplate('ui/horizen-row'))
                assert(clone:find('row-text')~=nil)
                local list=root:add('list',{choices={'Alpha','Beta'}})
                await(list:setListTemplate('ui/horizen-row','row-text'))
                list:setValue(2);assert(list:getValue()==2)
                list:setChoices({'Gamma','Delta'});assert(list:getValue()==0)
                clone:remove();assert(not clone:isAlive())
                local voice=await(Audio.play('audio/horizen-tone',{delay=5,volume=0.4,pan=0.25},owner))
                assert(voice:getState()=='scheduled')
                voice:configureFilters({lowPass=3000,echo={delay=100,decay=0.3,wet=0.4}})
                assert(not pcall(function() voice:configureFilters({lowPass=-1}) end))
                voice:configureFilters({});voice:stop();assert(not voice:isAlive())
                local actor=Entity.create({},owner)
                actor:addComponent('particleSystem')
                local particle=Graphics.particles(actor)
                particle:stop(true)
                particle:configure({duration=2,loop=false,lifetime=1,rate=20,shape='Sphere',radius=0.5,noise=true,noiseStrength=0.2,velocity={x=0,y=1,z=0}})
                assert(not pcall(function() particle:configure({duration=-1}) end))
                particle:play();particle:emit(3);assert(particle:getCount()>=3)
                local camera=Camera.create({active=false},owner)
                local target=Graphics.bindRenderTarget(camera,{width=64,height=64,depth=16},owner)
                assert(target:getWidth()==64 and target:getHeight()==64)
                Resources.close(owner);assert(not target:isAlive())
            end}");
        }

        [UnityTest]
        public IEnumerator TrustedComputeKernel_ProducesExpectedValues()
        {
            if (!SystemInfo.supportsComputeShaders) Assert.Ignore("Requires compute shader support.");
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('p8-compute')
                local kernel=await(Graphics.openCompute('compute/horizen-double',{kernel='DoubleValues',buffer='Values',count=8},owner))
                kernel:write({1,2,3,4,5,6,7,8})
                kernel:dispatch()
                local values=kernel:read()
                for i=1,8 do assert(math.abs(values[i]-2*i)<0.0001) end
                assert(not pcall(function() kernel:dispatch() end))
                kernel:close();assert(not kernel:isAlive())
                Resources.close(owner)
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
            game.BeginStartup(); game.Start(GameManifest.Load(), source, "Test", false);
            deadline = Time.realtimeSinceStartupAsDouble + 30;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime); yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
        private sealed class TestLog : IGameLog
        {
            internal readonly List<string> Errors = new List<string>();
            public void Info(string value) { }
            public void Warning(string value) { }
            public void Error(string value) => Errors.Add(value);
        }
    }
}
