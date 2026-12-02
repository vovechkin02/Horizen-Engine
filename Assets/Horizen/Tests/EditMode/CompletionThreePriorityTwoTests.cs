using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Exercises detached recipe editing and checkpoint validation without native scene initialization.</summary>
    public sealed class CompletionThreePriorityTwoTests
    {
        [Test]
        public void RecipeEditingPreservesOriginalAndValidatesNewCapabilities()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local base=Character.makeRecipe({controller='ai',health=false,standardAbilities=false})
                base.customAbilities={{name='Lua/Old'}}
                base.installOrder={{group='customAbilities',index=1}}
                local changed=Character.editRecipe(base,{customAbilities={{name='Lua/Charge',gate=false,grounded='grounded',minimumSpeed=1,stopWhenConditionLost=true}},customMovementTypes={{name='Lua/Strafe',firstPerson=true,deadzone=0.15,inputRotation=90,horizontalScale=-1,forwardScale=0.7}}})
                assert(base.customAbilities[1].name=='Lua/Old' and base.installOrder~=nil)
                assert(changed.installOrder==nil and Character.validateRecipe(changed))
                local result=Character.editRecipe(changed,{clear={'customAbilities','customMovementTypes'}})
                assert(result.customAbilities==nil and result.customMovementTypes==nil)
                assert(not pcall(Character.editRecipe,base,{clear={'definition'}}))
                assert(not pcall(Character.editRecipe,base,{definition={controller='player'}}))
                assert(not pcall(Character.editRecipe,base,{customAbilities={{name='Lua/Bad',grounded='wrong'}}}))
                assert(not pcall(Character.editRecipe,base,{customAbilities={{name='Lua/Bad',minimumSpeed=-1}}}))
                assert(not pcall(Character.editRecipe,base,{customMovementTypes={{name='Lua/Bad',deadzone=1}}}))
                assert(not pcall(Character.editRecipe,base,{clear={'customAbilities'},customAbilities={}}))
                assert(not pcall(Character.editRecipe,Character.makePrefabRecipe('prefabs/authored'),{definition={controller='ai'}}))
            end}", "Test", true);
            for (var i = 0; i < 30 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }

        [Test]
        public void PreviousManifestIsAccepted()
        {
            Assert.DoesNotThrow(() => GameManifest.Parse(GameManifestTests.ValidJson.Replace("0.1.0", "0.19.21")));
        }
    }
}
