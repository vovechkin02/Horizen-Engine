using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Checks the exposed entry points and rejects fabricated item and character receivers.</summary>
    public sealed class StageSevenRuntimeTests
    {
        [Test]
        public void ItemModule_RejectsUnregisteredCharacterHandles()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                assert(type(Item.create)=='function' and type(Item.createDefinition)=='function')
                assert(not pcall(Item.create, {}, {}))
                assert(not pcall(Item.createDefinition, {}, {id=100,name='Invalid'}))
            end}", "Test", true);
            for (var i=0; i<10 && game.State==GameState.Starting; i++) game.Tick(0.1,0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
