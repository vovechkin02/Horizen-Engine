using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Opt-in live UGS test. Requires a linked project with Authentication, Lobby and Relay enabled.</summary>
    public sealed class StageElevenCloudTests
    {
        [UnityTest, Explicit("Contacts Unity Gaming Services and creates a private Relay session. Run only on a configured test project.")]
        public IEnumerator CloudHost_CreatesUpdatesSpawnsAndLeaves()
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
            game.Start(GameManifest.Load(), @"return {main=function()
                assert((await(Network.initialize())).initialized)
                local auth=await(Network.Auth.signInAnonymously())
                assert(auth.authorized and type(auth.playerId)=='string')
                Network.configure()
                await(Network.registerPrefab('sample','network/prefabs/sample'))
                local room=await(Network.Rooms.create({name='Horizen qualification',maxPlayers=2,private=true,gameMode='qualification'}))
                assert(room.isHost and room.connected and type(room.joinCode)=='string')
                assert(room.hostId==auth.playerId and room.playerCount==1)
                assert(Network.getStatus().role=='host' and Network.getStatus().cloudSession)
                assert(not pcall(Network.startHost))
                assert(not pcall(Scenes.load,'scenes/Stage4LevelA'))
                assert(not pcall(Network.Auth.signOut))
                assert((await(Network.Rooms.setProperty('map','qualification'))).properties.map=='qualification')
                await(Network.Rooms.setPlayerProperty('ready','true'))
                local refreshed=await(Network.Rooms.refresh())
                assert(refreshed.players[1].properties.ready=='true')
                local obj=Network.spawn('sample')
                assert(Network.getInfo(obj).owner=='0')
                assert(Network.despawn(obj))
                assert(await(Network.stop()))
                assert(Network.Rooms.getCurrent()==nil and not Network.getStatus().listening)
                assert(not Network.getStatus().cloudSession)
                Log.info('stage11 cloud complete')
            end}", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 180;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("stage11 cloud complete"));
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
