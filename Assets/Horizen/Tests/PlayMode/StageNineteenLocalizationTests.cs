using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Checks the sample Addressables catalogs and real runtime UI localization through a locale change.</summary>
    public sealed class StageNineteenLocalizationTests
    {
        [UnityTest]
        public IEnumerator AddressableCatalog_UpdatesNativeTextAndReleasesScope()
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 65;
            while (EngineBootstrapper.Current == null || EngineBootstrapper.Current.State == GameState.Starting)
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline));
                yield return null;
            }
            Assert.That(EngineBootstrapper.Current.State, Is.EqualTo(GameState.Running));
            var path = Path.Combine(Path.GetTempPath(), "horizen-stage19-play-" + Guid.NewGuid().ToString("N"));
            var log = new TestLog();
            try
            {
                using var game = new GameApplication(log, storageRoot: path);
                game.BeginStartup();
                game.Start(GameManifest.Load(), @"local Game={}
                    local label,owner
                    function Game.main()
                        await(Localization.load('en','localization/horizen-en'))
                        await(Localization.load('fr','localization/horizen-fr'))
                        owner=Resources.createScope('language-test')
                        local doc=UI.createTree(owner);label=doc:root():add('label')
                        Localization.bindText(label,'hud.play',nil,owner)
                        assert(label:getText()=='Preview sound')
                        Localization.setLocale('fr-FR')
                        assert(Localization.get('game.welcome',{name='Lua'})=='Bienvenue, Lua !')
                        Save.write('qualification',{locale=Localization.getLocale()},1)
                        assert(Save.read('qualification').data.locale=='fr-fr')
                    end
                    function Game.update()
                        if owner==nil then return end
                        assert(label:getText()=='Écouter le son')
                        Resources.close(owner);owner=nil
                        assert(not label:isAlive())
                        Log.info('stage19 localization complete')
                    end
                    return Game", "Test", true);
                deadline = Time.realtimeSinceStartupAsDouble + 30;
                while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
                {
                    game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                    yield return null;
                }
                Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
                game.Dispatch("update");
                Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
                Assert.That(log.Entries, Does.Contain("stage19 localization complete"));
            }
            finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
        }
        private sealed class TestLog : IGameLog
        {
            internal readonly List<string> Entries = new List<string>();
            internal readonly List<string> Errors = new List<string>();
            public void Info(string message) => Entries.Add(message);
            public void Warning(string message) => Entries.Add(message);
            public void Error(string message) => Errors.Add(message);
        }
    }
}
