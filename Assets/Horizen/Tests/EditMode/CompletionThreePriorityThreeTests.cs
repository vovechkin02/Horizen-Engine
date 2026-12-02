using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Validates the portable identity envelope without loading native inventory assets.</summary>
    public sealed class CompletionThreePriorityThreeTests
    {
        [Test]
        public void BlueprintAcceptsIdentifiedSlotsAndRejectsAmbiguousRosters()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local function item(id,slot,key)
                    return {schema=1,options={definition=id,slot=slot,instanceId=key,amount=1},definitions={{id=id}}}
                end
                local base={schema=1,carrier='test',character=Character.makeRecipe({controller='ai',inventory={collection='items/test',itemSetRule='rules/test'}}),items={item(700,0,'left'),item(700,1,'right')}}
                assert(Network.Recipes.validate(base))
                local function reject(edit)
                    local value=Data.copy(base);edit(value);assert(not pcall(Network.Recipes.validate,value))
                end
                reject(function(v) v.items[2].options.instanceId='left' end)
                reject(function(v) v.items[2].options.slot=0 end)
                reject(function(v) v.items[2].options.instanceId=nil end)
                reject(function(v) v.items[2].options.amount=2 end)
                reject(function(v) v.items[2].options.instanceId='invalid key' end)
                reject(function(v) v.items[2].options.dropPrefab='prefabs/drop' end)
                reject(function(v) v.stacks={{definition={id=700},amount=2}} end)
                reject(function(v) v.items[2].state={definitionId=700,slot=1,amount=1,instanceId='left'} end)
                base.items[2].state={schema=1,definitionId=700,slot=1,amount=1,instanceId='right',actions={},attributes={}}
                assert(Network.Recipes.validate(base))
            end}", "Test", true);
            for (var i = 0; i < 30 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }

        [Test]
        public void PreviousManifestIsAccepted()
        {
            Assert.DoesNotThrow(() => GameManifest.Parse(GameManifestTests.ValidJson.Replace("0.1.0", "0.19.22")));
        }
    }
}
