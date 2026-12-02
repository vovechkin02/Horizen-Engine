using System.Linq;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;

namespace Horizen.Tests
{
    /// <summary>Exercises native detached UI trees, validation, and global-state rollback without a graphical player.</summary>
    public sealed class StageEighteenRuntimeTests
    {
        [Test]
        public void DetachedUi_ControlsStylesAndScopedLifetime()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local owner=Resources.createScope('stage18-ui')
                local doc=UI.createTree(owner)
                local root=doc:root()
                root:setStyle({direction='row',padding=8,width='100%',background='#222222',radius=4})
                local label=root:add('label',{name='title',text='hello'})
                assert(doc:find('title')==label and label:getText()=='hello')
                label:setText('');assert(label:getText()=='')
                local field=root:add('textField',{text='Name',value='Example'})
                field:setValue('updated');assert(field:getValue()=='updated')
                local slider=root:add('sliderInt',{min=0,max=100,value=50})
                slider:setValue(75);assert(slider:getValue()==75)
                local choice=root:add('dropdown',{choices={'A','B'},value='B'})
                assert(choice:getValue()=='B');choice:setChoices({'C','D'});assert(choice:getValue()=='C')
                local toggle=root:add('toggle',{value=false});toggle:setValue(true);assert(toggle:getValue())
                local nested=root:add('panel');local child=nested:add('label',{text='nested'})
                local token=label:on('click',function() end,owner)
                assert(label:off(token) and not label:off(token))
                assert(not pcall(function() slider:setValue(101) end))
                assert(not pcall(function() slider:setValue(1.5) end))
                assert(not pcall(function() choice:setValue('missing') end))
                assert(not pcall(function() root:setStyle({unknown=1}) end))
                assert(not pcall(function() root:add('unknown') end))
                assert(not pcall(label.setText,root,'forged'))
                assert(not pcall(function() root:remove() end))
                nested:remove();assert(not nested:isAlive() and not child:isAlive())
                assert(not pcall(function() child:getText() end))
                assert(type(Application.getInfo().platform)=='string')
                assert(type(Graphics.getDevice().headless)=='boolean')
                assert(type(Graphics.getQualityLevels())=='table')
                assert(not pcall(Graphics.setQuality,{antiAliasing=3}))
                assert(not pcall(Audio.setMasterVolume,1.2))
                assert(not pcall(Time.setScale,-1))
                assert(not pcall(Application.setTargetFrameRate,0))
                Resources.close(owner);assert(not doc:isAlive() and not root:isAlive() and not label:isAlive())
            end}", "Test", true);
            for (var i = 0; i < 10 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }

        [Test]
        public void ImageLoad_ReleasesIndependentLeasesOnReplacementAndScopeClose()
        {
            var log = new RecordingGameLog();
            var provider = new FakeAssetProvider();
            var first = new Texture2D(2, 2);
            var second = new Texture2D(2, 2);
            try
            {
                provider.Content["first"] = first;
                provider.Content["second"] = second;
                using var game = new GameApplication(log, provider);
                game.BeginStartup();
                game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                    local owner=Resources.createScope('image-owner')
                    local doc=UI.createTree(owner)
                    local image=doc:root():add('image')
                    assert(await(image:loadImage('first'))==image)
                    assert(await(image:loadImage('second'))==image)
                    assert(not pcall(function() await(image:loadImage('missing')) end))
                    assert(image:isAlive())
                    Resources.close(owner)
                    assert(not image:isAlive())
                end}", "Test", true);
                for (var i = 0; i < 30 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
                Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
                Assert.That(provider.Requests.Count, Is.EqualTo(3));
                Assert.That(provider.Requests.All(request => request.Released), Is.True);
                Assert.That(provider.Releases, Is.EqualTo(3));
            }
            finally { Object.DestroyImmediate(first); Object.DestroyImmediate(second); }
        }

        [Test]
        public void GlobalOverrides_RestoreAtShutdown()
        {
            var originalVolume = AudioListener.volume;
            var originalPause = AudioListener.pause;
            var originalTime = Time.timeScale;
            var originalRate = Application.targetFrameRate;
            var log = new RecordingGameLog();
            var game = new GameApplication(log, new FakeAssetProvider());
            try
            {
                game.BeginStartup();
                game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                    Audio.setMasterVolume(0.35); Audio.setPaused(true)
                    Time.setScale(0.5);Application.setTargetFrameRate(45)
                    assert(math.abs(Audio.getMasterVolume()-0.35)<0.001 and Audio.isPaused())
                    assert(Time.getScale()==0.5 and Application.getTargetFrameRate()==45)
                end}", "Test", true);
                for (var i = 0; i < 10 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
                Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            }
            finally { game.Dispose(); }
            Assert.That(AudioListener.volume, Is.EqualTo(originalVolume));
            Assert.That(AudioListener.pause, Is.EqualTo(originalPause));
            Assert.That(Time.timeScale, Is.EqualTo(originalTime));
            Assert.That(Application.targetFrameRate, Is.EqualTo(originalRate));
        }
    }
}
