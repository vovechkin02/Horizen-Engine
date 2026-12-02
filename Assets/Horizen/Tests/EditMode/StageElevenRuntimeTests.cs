using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Verifies the cloud Lua API without initializing UGS or contacting live services.</summary>
    public sealed class StageElevenRuntimeTests
    {
        [Test]
        public void CloudApi_OfflineRejectsInvalidOperationsAndPreservesDirectBackend()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                assert(Network.getBackend()=='ngo')
                assert(Network.Rooms==Network.Sessions)
                assert(Network.Rooms.getCurrent()==nil)
                assert(Network.Rooms.getLastSessionId()==nil)
                assert(not Network.getStatus().cloudSession)
                assert(type(Network.Auth.getStatus().initialized)=='boolean')
                assert(type(Network.Matchmaking.search)=='function')
                assert(not Network.Matchmaking.cancel())
                assert(not pcall(Network.initialize))
                assert(not pcall(Network.Auth.signInAnonymously))
                assert(not pcall(Network.Auth.signOut))
                assert(not pcall(Network.Rooms.create,{maxPlayers=0}))
                assert(not pcall(Network.Rooms.create,{maxPlayers=4,transport='pun'}))
                assert(not pcall(Network.Rooms.create,{maxPlayers=4,password='short'}))
                assert(not pcall(Network.Rooms.create,{maxPlayers=4,properties={invalid={}}}))
                assert(not pcall(Network.Rooms.find))
                assert(not pcall(Network.Rooms.join,'room'))
                assert(not pcall(Network.Rooms.joinByCode,'code'))
                assert(not pcall(Network.Rooms.reconnect,'room'))
                assert(not pcall(Network.Rooms.leave))
                assert(not pcall(Network.Rooms.setProperty,'map','arena'))
                assert(not pcall(Network.Rooms.setPlayerProperty,'ready','true'))
                assert(not pcall(Network.Rooms.kick,'id'))
                assert(not pcall(Network.Matchmaking.search,{queue='test',attributes={x={}}}))
                assert(not Network.getStatus().pending)
            end}", "Test", true);
            for (var i = 0; i < 10 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
