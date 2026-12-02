using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Validates portable character recipe schemas without constructing native characters in Edit Mode.</summary>
    public sealed class CompletionTwoPriorityTwoTests
    {
        [Test]
        public void RecipeSchemasAndPortableCapabilityDefinitions()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local recipe=Character.makeRecipe({controller='ai',health=false,standardAbilities=false,name='recipe'})
                assert(recipe.schema==1 and type(recipe.definition)=='string')
                recipe.customAbilities={{name='Lua/Charge',duration=0.25,concurrent=true,animatorIndex=3}}
                recipe.customEffects={{name='Lua/Flash',duration=0.5}}
                recipe.customMovementTypes={{name='Lua/SlowWalk',firstPerson=true,inputScale=0.5,facing='fixed'}}
                assert(Character.validateRecipe(Data.decode(Data.encode(recipe))))
                local prefab=Character.makePrefabRecipe('characters/authored')
                assert(prefab.schema==1 and prefab.prefab=='characters/authored' and Character.validateRecipe(prefab))
                local malformed=Data.copy(recipe);malformed.prefab='characters/authored'
                assert(not pcall(Character.validateRecipe,malformed))
                malformed=Data.copy(recipe);malformed.schema=2
                assert(not pcall(Character.validateRecipe,malformed))
                malformed=Data.copy(recipe);malformed.customEffects[1].name='Lua/Charge'
                assert(not pcall(Character.validateRecipe,malformed))
                malformed=Data.copy(recipe);malformed.customAbilities[1].duration=-1
                assert(not pcall(Character.validateRecipe,malformed))
                malformed=Data.copy(recipe);malformed.customMovementTypes[1].inputScale=2
                assert(not pcall(Character.validateRecipe,malformed))
                malformed=Data.copy(recipe);malformed.customAbilities[1].animatorIndex=1.5
                assert(not pcall(Character.validateRecipe,malformed))
                malformed=Data.copy(recipe);malformed.customAbilities[1].unknown=true
                assert(not pcall(Character.validateRecipe,malformed))
                malformed=Data.copy(recipe);malformed.nativeAbilities={{type='Generic',properties={UnknownProperty=1}}}
                assert(not pcall(Character.validateRecipe,malformed))
                malformed=Data.copy(recipe);malformed.customMovementTypes[2]={name='Lua/Second',firstPerson=true}
                assert(not pcall(Character.validateRecipe,malformed))
                malformed=Data.copy(recipe);malformed.installOrder={{group='customAbilities',index=1}}
                assert(not pcall(Character.validateRecipe,malformed))
                recipe.installOrder={{group='customEffects',index=1},{group='customAbilities',index=1},{group='customMovementTypes',index=1}}
                assert(Character.validateRecipe(recipe))
                assert(not pcall(Character.makeRecipe,{controller='player'}))
                assert(Diagnostics.getApiContracts('Character').createRecipe.minArgs==1)
                for _,entry in ipairs(Character.getTypes('ability')) do assert(type(entry.requiredComponents)=='table') end
            end}", "Test", true);
            for (var i = 0; i < 30 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }

        [Test]
        public void PreviousCompletionManifestRemainsAccepted()
        {
            Assert.DoesNotThrow(() => GameManifest.Parse(GameManifestTests.ValidJson.Replace("0.1.0", "0.19.11")));
        }
    }
}
