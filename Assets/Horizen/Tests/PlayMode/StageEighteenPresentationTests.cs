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
    /// <summary>Qualifies the real Addressables presentation resources and native UI event delivery.</summary>
    public sealed class StageEighteenPresentationTests
    {
        [UnityTest]
        public IEnumerator NativeDocument_ChangesAreDeferredAndHandlesExpire()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("Requires a graphical player.");
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('ui-test')
                local doc=await(UI.create({panel='ui/horizen-panel',layout='ui/horizen-hud',styles={'ui/horizen-hud-style'}},owner))
                local slider=doc:find('volume');local status=doc:find('status')
                assert(slider~=nil and status~=nil)
                local calls=0
                local subscription=slider:on('change',function(event)
                    assert(event.element==slider and event.type=='change')
                    await(Time.nextFrame())
                    calls=calls+1;status:setText(tostring(event.value))
                end,owner)
                await(Time.nextFrame())
                slider:setValue(0.25,true);assert(calls==0)
                for i=1,30 do if calls==1 then break end await(Time.nextFrame()) end
                assert(calls==1 and tonumber(status:getText())==0.25)
                assert(slider:off(subscription));slider:setValue(0.75,true)
                await(Time.nextFrame());await(Time.nextFrame());assert(calls==1)
                Resources.close(owner);assert(not doc:isAlive() and not slider:isAlive())
                Log.info('stage18 complete')
            end}");
        }

        [UnityTest]
        public IEnumerator MaterialAndAudio_UseScopedNativeResources()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("Requires graphics fixture.");
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('presentation-test')
                local actor=await(Entity.spawn('prefabs/horizen-renderer',{name='stage18-fixture'},owner))
                local renderer=Graphics.getRenderer(actor)
                assert(renderer~=nil and renderer:getMaterialCount()==1)
                local matScope=Resources.createScope('material-test',owner)
                local mat=await(Graphics.bindMaterial(actor,'materials/horizen-sample',0,matScope))
                local color=mat:hasProperty('_BaseColor') and '_BaseColor' or '_Color'
                assert(mat:hasProperty(color))
                mat:setColor(color,{r=0.25,g=0.5,b=0.75,a=1})
                assert(math.abs(mat:getColor(color).g-0.5)<0.01)
                assert(not pcall(function() await(Graphics.bindMaterial(actor,'materials/horizen-sample',0,owner)) end))
                Resources.close(matScope);assert(not mat:isAlive())
                local next=await(Graphics.bindMaterial(actor,'materials/horizen-sample',0,owner))
                assert(next:isAlive())
                local sound=await(Audio.play('audio/horizen-tone',{startPaused=true,follow=actor,spatialBlend=1,volume=0.5},owner))
                assert(sound:isAlive() and sound:getState()=='paused' and sound:getDuration()>0)
                sound:setVolume(0.25);assert(math.abs(sound:getVolume()-0.25)<0.001)
                assert(not pcall(function() sound:setPosition(Vector3.new(0,0,0)) end))
                assert(not pcall(function() sound:setPitch(0) end))
                actor:destroy();await(Time.nextFrame())
                assert(not next:isAlive() and not sound:isAlive())
                Resources.close(owner)
                Log.info('stage18 complete')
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
            game.Start(GameManifest.Load(), source, "Test", false);
            deadline = Time.realtimeSinceStartupAsDouble + 30;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("stage18 complete"));
        }
        private sealed class TestLog : IGameLog
        {
            internal readonly List<string> Entries = new List<string>();
            internal readonly List<string> Errors = new List<string>();
            public void Info(string value) => Entries.Add(value);
            public void Warning(string value) => Entries.Add(value);
            public void Error(string value) => Errors.Add(value);
        }
    }
}
