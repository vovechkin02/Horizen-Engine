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
    /// <summary>Exercises native runtime images, audio routing, particle modules and asynchronous compute readback.</summary>
    public sealed class CompletionTwoPriorityNinePresentationTests
    {
        [UnityTest]
        public IEnumerator RuntimeTextureAudioAndParticles_ReleaseDependencies()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("Requires a graphical player.");
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('runtime-presentation')
                local doc=UI.createTree(owner)
                local image=doc:root():add('image')
                local texture=Graphics.createTexture({width=4,height=4,color='#000000',filter='Point'},owner)
                texture:setPixels(1,1,2,1,{'#ff0000','#00ff00'})
                assert(texture:getPixel(1,1).r>0.99 and texture:getPixel(2,1).g>0.99)
                assert(not pcall(texture.setPixels,texture,3,3,2,2,{}))
                image:setRuntimeImage(texture)
                texture:close();assert(not texture:isAlive() and image:isAlive())
                local camera=Camera.create({active=false},owner)
                local target=Graphics.bindRenderTarget(camera,{width=64,height=64,depth=16},owner)
                image:setRuntimeImage(target)
                target:close();assert(not target:isAlive())
                local bus=Audio.createBus('fx',{volume=0.5},owner)
                local voice=await(Audio.play('audio/horizen-tone',{bus='fx',volume=0.8,startPaused=true},owner))
                assert(math.abs(voice:getEffectiveVolume()-0.4)<0.001)
                voice:setVolume(0.6);assert(math.abs(voice:getVolume()-0.6)<0.001)
                bus:setMuted(true);assert(voice:getEffectiveVolume()==0)
                bus:setMuted(false);assert(math.abs(voice:getEffectiveVolume()-0.3)<0.001)
                bus:close();assert(not voice:isAlive())
                local actor=Entity.create({},owner);actor:addComponent('particleSystem')
                local particles=Graphics.particles(actor)
                particles:stop(true)
                particles:configure({duration=2,loop=false})
                assert(not pcall(particles.configureAdvanced,particles,{bursts={{time=3,count=5}}}))
                particles:configureAdvanced({bursts={{time=0,count=3}},sizeCurve={{time=0,value=1},{time=1,value=0}},colorGradient={{time=0,color='#ffffff'},{time=1,color='#ffffff00'}},trails={enabled=true,ratio=0.5,lifetime=0.2},collision={enabled=false}})
                particles:play();particles:emit(3);assert(particles:getCount()>=3)
                Resources.close(owner)
            end}");
        }

        [UnityTest, Explicit("Requires Setup Sample Game, rebuilt Addressables and a graphical player.")]
        public IEnumerator ScopedTwoWayBindingsAndNestedAudioUseNativePresentation()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("Requires a graphical player.");
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('bound-presentation')
                local doc=await(UI.create({panel='ui/horizen-panel'},owner))
                local model={volume=0.25}
                local slider=doc:root():add('slider',{min=0,max=1})
                slider:bindData(model,'volume','value','twoWay',owner)
                assert(math.abs(slider:getValue()-0.25)<0.001)
                slider:setValue(0.5,true)
                await(Time.nextFrame());assert(math.abs(model.volume-0.5)<0.001)
                slider:setValue(0.75,true);model.volume=0.125
                await(Time.nextFrame());assert(math.abs(slider:getValue()-0.125)<0.001 and math.abs(model.volume-0.125)<0.001)
                slider:unbindData();slider:setValue(1,true);await(Time.nextFrame());assert(math.abs(model.volume-0.125)<0.001)
                local master=Audio.createBus('parent',{volume=0.5},owner)
                local effects=Audio.createBus('child',{parent='parent',volume=0.5},owner)
                local voice=await(Audio.play('audio/horizen-tone',{bus='child',volume=0.8,startPaused=true},owner))
                assert(math.abs(voice:getEffectiveVolume()-0.2)<0.001)
                master:setMuted(true);assert(voice:getEffectiveVolume()==0)
                master:close();assert(not effects:isAlive() and not voice:isAlive())
                Resources.close(owner)
            end}");
        }

        [UnityTest]
        public IEnumerator AsyncComputeReadback_ValidatesAndReturnsValues()
        {
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback) Assert.Ignore("Requires compute and asynchronous GPU readback support.");
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('gpu-readback')
                local kernel=await(Graphics.openCompute('compute/horizen-double',{kernel='DoubleValues',buffer='Values',count=8},owner))
                kernel:write({1,2,3,4,5,6,7,8});kernel:dispatch()
                local pending=kernel:readAsync()
                assert(not pcall(kernel.write,kernel,{1,1,1,1,1,1,1,1}))
                local values=await(pending)
                for i=1,8 do assert(math.abs(values[i]-2*i)<0.0001) end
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
