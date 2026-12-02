using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Checks compatibility, registration and offline authority rejection.</summary>
    public sealed class PriorityThreeRuntimeTests
    {
        [Test]
        public void NetworkModules_ExposeNewApisAndRejectOfflineMutations()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                assert(type(Network.Scenes.configure)=='function')
                assert(type(Network.Admission.configure)=='function')
                assert(type(Network.Control.assign)=='function')
                assert(type(Network.Loot.spawn)=='function')
                assert(type(Network.Variables.resync)=='function')
                assert(#Network.Scenes.getConfigured()==0)
                assert(#Network.Scenes.getLoaded()==0)
                assert(not Network.Scenes.getStatus().busy)
                assert(not Network.Admission.getStatus().enabled)
                assert(Network.Control.getLocal()==nil)
                assert(not pcall(Network.Scenes.load,'Priority3MapA'))
                assert(not pcall(Network.Scenes.transition,'Priority3MapB'))
                assert(not pcall(Network.Control.move,0,1))
                assert(not pcall(Network.Control.move,0,2))
                assert(not pcall(Network.Loot.spawn,'loot',7001,1,{}))
                assert(not pcall(Network.Variables.resync))
            end}", "Test", true);
            for (var i = 0; i < 10 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }

        [Test]
        public void Manifest_AcceptsPriorityTwo()
        {
            Assert.DoesNotThrow(() => GameManifest.Parse(GameManifestTests.ValidJson.Replace("0.1.0", "0.19.2")));
        }
    }
}
