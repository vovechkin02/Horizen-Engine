using System;
using System.IO;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using Horizen.Development;
using MoonSharp.Interpreter;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Horizen.Tests
{
    /// <summary>Checks portable world checkpoints, transactional settings, profile bundles, localization and editor controls.</summary>
    public sealed class PriorityNineRuntimeTests
    {
        private string directory;
        [SetUp]
        public void Setup()
        {
            directory = Path.Combine(Path.GetTempPath(), "horizen-priority9-" + Guid.NewGuid().ToString("N"));
        }
        [TearDown]
        public void Cleanup()
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }

        [Test]
        public void WorldCheckpointsRestoreStableRosterAcrossVms()
        {
            Run(@"return {main=function()
                local entity=Entity.create({name='checkpoint',position=Vector3.new(2,3,4)})
                assert(WorldState.track('crate',entity))
                assert(not pcall(WorldState.track,'duplicate',entity))
                WorldState.save('world')
                local state=WorldState.capture()
                entity:setPosition(Vector3.new(7,8,9))
                state.entities.crate.rotation={x=0,y=0,z=0,w=0}
                assert(not pcall(WorldState.restore,state))
                assert(entity:getPosition().x==7)
                assert(WorldState.load('world') and entity:getPosition().x==2)
                WorldState.untrack('crate')
            end}");
            Run(@"return {main=function()
                local entity=Entity.create({name='new-instance',position=Vector3.new(50,0,0)})
                WorldState.track('crate',entity)
                assert(WorldState.load('world'))
                assert(entity:getPosition().z==4)
                local extra=Entity.create({name='extra'})
                WorldState.track('extra',extra)
                entity:setPosition(Vector3.new(8,0,0))
                assert(not pcall(WorldState.load,'world') and entity:getPosition().x==8)
            end}");
        }

        [Test]
        public void SettingsRollbackAndPluralRules()
        {
            Run(@"return {main=function()
                local volume=Audio.getMasterVolume()
                Settings.define({schema=1,values={masterVolume={type='number',default=0.25},targetFrameRate={type='integer',default=0}}})
                assert(not pcall(Settings.applyPresentation))
                assert(math.abs(Audio.getMasterVolume()-volume)<0.001)
                Settings.set('targetFrameRate',60)
                assert(Settings.applyPresentation())
                assert(math.abs(Audio.getMasterVolume()-0.25)<0.001)
                assert(Localization.pluralCategory(2,'sl')=='two')
                assert(Localization.pluralCategory('1.0','en')=='other')
                assert(Localization.pluralCategory(0,'pt')=='one')
                assert(Localization.pluralCategory(0,'pt-PT')=='other')
                assert(Localization.pluralCategory(22,'en',true)=='two')
                assert(Localization.pluralCategory(11,'en',true)=='other')
                assert(Localization.pluralCategory(0,'ar')=='zero')
                assert(Localization.pluralCategory(4,'ar')=='few')
                assert(Localization.pluralCategory(1.5,'ru')=='other')
                assert(not pcall(Localization.pluralCategory,'1.2345678901234','en'))
                Localization.register('en',{rank={one='first',two='second',few='third',other='other'}})
                Localization.setLocale('en')
                assert(Localization.ordinal('rank',2)=='second')
                local doc=UI.createTree()
                Localization.bindDirection(doc:root(),true)
                Localization.setLocale('ar')
                assert(Localization.getDirection()=='rtl')
                doc:dispose()
            end}");
        }

        [Test]
        public void InputBundleRejectsIncompatibleLayoutWithoutChangingSettings()
        {
            var asset = ScriptableObject.CreateInstance<InputActionAsset>();
            var map = new InputActionMap("Gameplay");
            map.AddAction("Jump", InputActionType.Button, "<Keyboard>/space");
            map.AddAction("Move", InputActionType.Value);
            asset.AddActionMap(map);
            try
            {
                var provider = new FakeAssetProvider();
                provider.Content["input/test"] = asset;
                Run(@"return {main=function()
                    local first=await(Input.load('input/test'))
                    local second=await(Input.load('input/test'))
                    Settings.define({schema=1,values={difficulty={type='integer',default=1}}})
                    Settings.set('difficulty',3)
                    first:setBinding('Gameplay/Jump',0,'<Keyboard>/j')
                    Settings.saveBundle('player',first)
                    Settings.reset()
                    second:addComposite('Gameplay/Move','2DVector',{up='<Keyboard>/w',down='<Keyboard>/s',left='<Keyboard>/a',right='<Keyboard>/d'})
                    assert(not pcall(Settings.loadBundle,'player',second))
                    assert(Settings.get('difficulty')==1)
                    first:resetBindings()
                    assert(Settings.loadBundle('player',first))
                    assert(Settings.get('difficulty')==3 and first:getBindings('Gameplay/Jump')[1].effectivePath=='<Keyboard>/j')
                    assert(#Settings.listBundles()==1)
                end}", provider);
            }
            finally { UnityEngine.Object.DestroyImmediate(asset); }
        }

        [Test]
        public void EditorReloadAndCooperativeCheckpoint()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider(), directory);
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"local Game={}
                local ready=false
                function Game.main()
                    assert(require('test').value==1)
                    await(Time.nextFrame())
                    assert(require('test').value==2)
                    await(DebugTools.checkpoint('after-reload',{score=5}))
                    ready=true
                end
                function Game.update() assert(ready) end
                return Game", "Test", true, new Dictionary<string,string>{{"scripts/test","return {value=1}"}});
            Assert.That(DevelopmentControl.Available, Is.True);
            Assert.Catch<Exception>(() => DevelopmentControl.Reload("test", "function ("));
            DevelopmentControl.Reload("test", "return {value=2}");
            DevelopmentControl.SetBreakpoint("after-reload", true);
            for (var i = 0; i < 10 && DevelopmentControl.GetPaused().Length == 0; i++) game.Tick(0.1, 0.1);
            Assert.That(DevelopmentControl.GetPaused().Length, Is.EqualTo(1), string.Join("; ", log.Errors));
            var pause = DevelopmentControl.GetPaused()[0];
            StringAssert.Contains("score", pause.StatePreview);
            DevelopmentControl.Resume(pause.Id);
            for (var i = 0; i < 30 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            game.Dispatch("update", DynValue.NewNumber(0.1));
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }

        private void Run(string source, FakeAssetProvider provider = null)
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, provider ?? new FakeAssetProvider(), directory);
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), source, "Test", true);
            for (var i = 0; i < 50 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
