using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Checks the preserved item entry points and the preceding release manifest.</summary>
    public sealed class PriorityTwoRuntimeTests
    {
        [Test]
        public void PriorManifest_RemainsCompatible()
        {
            Assert.DoesNotThrow(() => GameManifest.Parse(GameManifestTests.ValidJson.Replace("0.1.0", "0.19.1")));
        }

        [Test]
        public void ItemEntryPoints_RejectForgedCharacter()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                assert(not pcall(Item.create, {}, {actions={{type='Magic'}}}))
                assert(not pcall(Item.createDefinition, {}, {id=123,name='Invalid'}))
            end}", "Test", true);
            for (var i = 0; i < 10 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
