using System;
using System.IO;
using System.Linq;
using Horizen.Configuration;
using Horizen.Core;
using Horizen.Development;
using Horizen.Persistence;
using MoonSharp.Interpreter;
using NUnit.Framework;
using UnityEngine;

namespace Horizen.Tests
{
    /// <summary>Exercises actual local storage, profile validation, catalog loading, and diagnostics in isolated test directories.</summary>
    public sealed class StageNineteenRuntimeTests
    {
        private string directory;
        [SetUp]
        public void Setup() { directory = Path.Combine(Path.GetTempPath(), "horizen-stage19-" + Guid.NewGuid().ToString("N")); }
        [TearDown]
        public void Cleanup() { if (Directory.Exists(directory)) Directory.Delete(directory, true); }

        [Test]
        public void DataCodec_RejectsUnsafeAndMalformedValues()
        {
            var script = new Script();
            var first = script.DoString("return {z=1,a={true,'héllo',3},[2]=false}");
            var second = script.DoString("return {[2]=false,a={true,'héllo',3},z=1}");
            var bytes = LuaDataCodec.Encode(first);
            Assert.That(bytes, Is.EqualTo(LuaDataCodec.Encode(second)));
            var copy = LuaDataCodec.Decode(script, bytes);
            Assert.That(copy.Table.Get("a").Table.Get(2).String, Is.EqualTo("héllo"));
            copy.Table.Get("a").Table.Set(2, DynValue.NewString("changed"));
            Assert.That(first.Table.Get("a").Table.Get(2).String, Is.EqualTo("héllo"));
            Assert.Throws<InvalidDataException>(() => LuaDataCodec.Encode(script.DoString("local t={}; t.self=t; return t")));
            Assert.Throws<InvalidDataException>(() => LuaDataCodec.Encode(script.DoString("return setmetatable({}, {})")));
            Assert.Throws<InvalidDataException>(() => LuaDataCodec.Encode(DynValue.NewNumber(double.NaN)));
            Assert.Throws<InvalidDataException>(() => LuaDataCodec.Encode(DynValue.NewString(new string('a', 65537))));
            Assert.Throws<InvalidDataException>(() => LuaDataCodec.Decode(script, bytes.Concat(new byte[] { 0 }).ToArray()));
            Assert.Throws<InvalidDataException>(() => LuaDataCodec.Decode(script, new byte[] { 99, 0 }));
        }

        [Test]
        public void Saves_PersistAcrossVmsAndRecoverCorruptionWithoutDestroyingBackup()
        {
            Run(@"return {main=function()
                assert(Save.read('slot')==nil and not Save.exists('slot'))
                local metadata=Save.write('slot',{score=10,items={'a','b'}},2)
                assert(metadata.valid and metadata.schema==2 and not metadata.hasBackup)
                assert(Save.capture('slot',function() return {score=20} end,3).hasBackup)
                assert(Save.read('slot').data.score==20 and Save.read('slot',true).data.score==10)
                assert(not pcall(Save.write,'../escape',{}))
                assert(not pcall(Save.write,'con',{}))
                assert(not pcall(Save.write,'slot',{callback=function() end}))
                assert(Save.read('slot').data.score==20)
                Storage.set('progress','unlocked',{1,2,3});Storage.set('progress','score',10)
                assert(Storage.remove('progress','score') and not Storage.remove('progress','score'))
                assert(Storage.get('progress','score',7)==7)
            end}");
            var primary = Directory.GetFiles(directory, "slot.hzdata", SearchOption.AllDirectories).Single();
            Assert.That(File.Exists(primary + ".bak"), Is.True);
            File.WriteAllBytes(primary, new byte[] { 1, 2, 3 });
            Run(@"return {main=function()
                assert(Save.exists('slot') and not Save.list()[1].valid and Save.list()[1].hasBackup)
                assert(not pcall(Save.read,'slot'))
                assert(not pcall(Save.write,'slot',{score=100}))
                assert(Save.restoreBackup('slot').schema==2)
                assert(Save.restore('slot',function(value,schema) assert(value.score==10 and schema==2) end))
                assert(Save.read('slot',true).data.score==10)
                assert(Storage.get('progress','unlocked')[3]==3)
                assert(Storage.get('progress','score')==nil)
                assert(Save.delete('slot') and not Save.exists('slot') and #Save.list()==0)
                assert(Storage.clear('progress') and #Storage.list()==0)
            end}");
        }

        [Test]
        public void Settings_ValidateAndRestoreNativeOverrides()
        {
            var original = AudioListener.volume;
            try
            {
                Run(@"return {main=function()
                    Settings.define({schema=2,values={masterVolume={type='number',default=0.5,min=0,max=1},locale={type='string',default='en',choices={'en','fr'}},difficulty={type='integer',default=2,min=1,max=5}}})
                    Settings.set('masterVolume',0.25);Settings.set('locale','fr')
                    assert(not pcall(Settings.set,'difficulty',2.5))
                    assert(not pcall(Settings.import,{difficulty=3,locale='invalid'}))
                    assert(Settings.get('difficulty')==2)
                    Settings.applyPresentation();assert(math.abs(Audio.getMasterVolume()-0.25)<0.001 and Localization.getLocale()=='fr')
                    Settings.save('profile');Settings.reset();assert(Settings.get('locale')=='en')
                    assert(Settings.load('profile') and Settings.get('locale')=='fr')
                    assert(Settings.readProfile('profile').schema==2)
                end}");
                Assert.That(AudioListener.volume, Is.EqualTo(original).Within(0.001));
                Run(@"return {main=function()
                    Settings.define({schema=3,values={masterVolume={type='number',default=1,min=0,max=1},locale={type='string',default='en'},difficulty={type='integer',default=1}}})
                    assert(not pcall(Settings.load,'profile'))
                    assert(Settings.get('masterVolume')==1)
                    Settings.import(Settings.readProfile('profile').data)
                    assert(Settings.get('locale')=='fr' and Settings.get('difficulty')==2)
                    Settings.save('profile');assert(Settings.readProfile('profile').schema==3)
                end}");
            }
            finally { AudioListener.volume = original; }
        }

        [Test]
        public void Localization_AsyncCatalogFallbackPluralUiAndDiagnostics()
        {
            var provider = new FakeAssetProvider();
            provider.Content["catalog"] = "{\"schema\":1,\"entries\":[{\"key\":\"hello\",\"kind\":\"text\",\"text\":\"Hello {name}\"}]}";
            provider.Content["bad"] = "{\"schema\":9,\"entries\":[]}";
            Run(@"local Game={}
                local label,scope
                function Game.main()
                    assert(await(Localization.load('en','catalog'))=='catalog')
                    assert(not pcall(function() await(Localization.load('en','bad')) end))
                    Localization.register('fr',{hello='Bonjour {name}',apples={one='{count} pomme',other='{count} pommes'}})
                    Localization.register('ru',{apples={one='one',few='few',many='many',other='other'}})
                    Localization.setLocale('ru');assert(Localization.plural('apples',22)=='few' and Localization.plural('apples',11)=='many')
                    Localization.setLocale('fr-CA');assert(Localization.get('hello',{name='Lua'})=='Bonjour Lua')
                    assert(Localization.plural('apples',2)=='2 pommes')
                    assert(Localization.get('absent')=='absent')
                    assert(not pcall(Localization.register,'fr',{bad={one='missing other'}}))
                    scope=Resources.createScope('localized-ui')
                    local ui=UI.createTree(scope); label=ui:root():add('label')
                    Localization.bindText(label,'hello',{name='Lua'},scope)
                    assert(label:getText()=='Bonjour Lua')
                    Localization.setLocale('en-US')
                    local timer=Diagnostics.begin('test');assert(Diagnostics.finish(timer)>=0)
                    assert(not pcall(Diagnostics.finish,timer))
                    assert(Diagnostics.getTimings().test.count==1)
                    assert(type(Diagnostics.getApi().Save)=='table' and type(Diagnostics.getStats().entities)=='number')
                    Log.info('diagnostic-test');local logs=Diagnostics.getLogs();assert(logs[#logs].message=='diagnostic-test')
                end
                function Game.update()
                    assert(label:getText()=='Hello Lua')
                    Resources.close(scope)
                end
                return Game", provider, dispatch: true);
            Assert.That(provider.Releases, Is.EqualTo(2));
        }

        [Test]
        public void CompileOnlyValidation_DoesNotExecuteLua()
        {
            Assert.DoesNotThrow(() => ContentValidation.ValidateLua("error('must not execute')", "compile-only"));
            Assert.Catch<Exception>(() => ContentValidation.ValidateLua("function (", "invalid"));
            Assert.Catch<Exception>(() => ContentValidation.ValidateLocalization("{\"schema\":1,\"entries\":[{\"key\":\"a\",\"kind\":\"plural\",\"forms\":[]}]}"));
            Assert.DoesNotThrow(() => GameManifest.Parse(GameManifestTests.ValidJson.Replace("0.1.0", "0.18.0")));
        }

        private void Run(string source, FakeAssetProvider provider = null, bool dispatch = false)
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, provider ?? new FakeAssetProvider(), directory);
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), source, "Test", true);
            for (var i = 0; i < 30 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            if (dispatch) game.Dispatch("update", DynValue.NewNumber(0.1));
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
