using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Verifies invalid Stage 8 definitions fail before starting native construction.</summary>
    public sealed class StageEightRuntimeTests
    {
        [Test]
        public void Character_RejectsInvalidAttributeDefinitions()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                assert(not pcall(Character.create,{attributes={{name='Stamina',maximum=10}}}))
                assert(not pcall(Character.create,{attributes={{name='Health',maximum=0}}}))
                assert(not pcall(Character.create,{attributes={{name='Health'},{name='Health'}}}))
                assert(not pcall(Character.create,{attributes={{name='Health'}},shieldAttribute='Health'}))
                assert(not pcall(Character.create,{attributes={{name='Health'}},shieldAttribute='Absent'}))
                assert(not pcall(Character.create,{health=false,attributes={{name='Shield'}},shieldAttribute='Shield'}))
            end}", "Test", true);
            for (var i = 0; i < 10 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
