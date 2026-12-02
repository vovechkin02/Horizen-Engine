using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Checks the offline network API and rejects forged or lossy native identities.</summary>
    public sealed class StageTenRuntimeTests
    {
        [Test]
        public void Network_OfflineAndIdentityValidation()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                assert(Network.getBackend()=='ngo')
                local status=Network.getStatus()
                assert(status.role=='offline' and not status.listening and not status.connected)
                assert(Network.getLocalClientId()==nil and #Network.getPrefabs()==0)
                assert(Network.find('18446744073709551615')==nil)
                for _,id in ipairs({-1,0,1.5,'01','-1','18446744073709551616'}) do
                    assert(not pcall(Network.find,id))
                end
                assert(not pcall(Network.spawn,'unknown'))
                assert(not pcall(Network.despawn,{}))
                assert(not pcall(Network.changeOwnership,{},'0'))
                assert(not pcall(Network.getClients))
                assert(not pcall(Network.configure))
            end}", "Test", true);
            for (var i=0; i<10 && game.State==GameState.Starting; i++) game.Tick(0.1,0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ",log.Errors));
        }
    }
}
