using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Checks the explicit command API and rejects offline/forged receivers.</summary>
    public sealed class StageTwelveRuntimeTests
    {
        [Test]
        public void Replication_OfflineCannotMutateNetworkCharacters()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local api=Network.Characters
                for _,name in ipairs({'spawn','getAll','canWrite','getSnapshot','move','faceDirection','moveTo','stop','teleport','startAbility','stopAbility','pickup','remove','equip','unequip','use','stopUse','reload','aim','damage','heal','setAttribute','respawn'}) do
                    assert(type(api[name])=='function')
                end
                local e=Entity.create({name='offline-only'})
                assert(not api.canWrite(e))
                assert(not pcall(api.canWrite, {}))
                assert(not pcall(api.getSnapshot,e))
                assert(not pcall(api.damage,e,10))
                assert(not pcall(api.spawn,'unregistered'))
                assert(not pcall(api.getAll))
                assert(not Network.getStatus().listening)
            end}", "Test", true);
            for (var i=0; i<10 && game.State==GameState.Starting; i++) game.Tick(0.1,0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ",log.Errors));
        }

        [Test]
        public void PreviousStageManifest_RemainsSupported()
        {
            var json = GameManifestTests.ValidJson.Replace("0.1.0", "0.11.0");
            Assert.DoesNotThrow(() => GameManifest.Parse(json));
        }
    }
}
