using System;
using System.Reflection;
using Horizen.Configuration;
using Horizen.Core;
using Horizen.Lifetimes;
using Horizen.Scripting;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Checks schema validation, exact item identity and global permissions before native construction.</summary>
    public sealed class CompletionTwoPriorityFiveTests
    {
        [Test]
        public void RecipeBlueprintRejectsInvalidSourcesAndLoadouts()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local recipe=Character.makeRecipe({controller='ai',standardAbilities=false,health=false})
                local good={schema=1,carrier='carrier',character=recipe}
                assert(Network.Recipes.validate(good))
                local function reject(value) assert(not pcall(Network.Recipes.validate,value)) end
                local wrong=Data.copy(good);wrong.schema=2;reject(wrong)
                wrong=Data.copy(good);wrong.character=Character.makePrefabRecipe('prefabs/test');reject(wrong)
                wrong=Data.copy(good);wrong.character=Character.makeRecipe({controller='player',input='input/test'});reject(wrong)
                wrong=Data.copy(good);wrong.character.spawn={active=false};reject(wrong)
                wrong=Data.copy(good);wrong.character.customAbilities={{name='Lua/Test',duration=1}};reject(wrong)
                wrong=Data.copy(good);wrong.attributes={{name='Health',min=0,max=100,value=101}};reject(wrong)
                wrong=Data.copy(good);wrong.stacks={{definition={id=3},amount=1}};reject(wrong)
                local withInventory=Character.makeRecipe({controller='ai',inventory={collection='items/test',itemSetRule='rules/test'}})
                local item={schema=1,options={definition=4294967295,slot=0},definitions={{id=4294967295}}}
                local value={schema=1,carrier='carrier',character=withInventory,items={item}}
                assert(Network.Recipes.validate(value))
                value.items[1].definitions[1].id=4294967294;reject(value)
                value.items[1].definitions[1].id=4294967295
                value.items[2]=Data.copy(item);reject(value)
                assert(not pcall(Network.Recipes.spawn,good))
                assert(Diagnostics.getApiContracts('Network')['Recipes.spawn'].permission=='globalLifecycle')
            end}", "Test", true);
            for (var i = 0; i < 30 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }

        [Test]
        public void RestrictedInvocationCannotSpawnOrReclaimRecipe()
        {
            using var root = new ResourceScope("game");
            using var runtime = new LuaRuntime(GameManifest.Parse(GameManifestTests.ValidJson), new RecordingGameLog(), _ => { }, root, new FakeAssetProvider());
            using var invocation = root.CreateChild("invocation");
            typeof(ResourceScope).GetProperty("RestrictScopeAccess", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(invocation, true);
            var function = runtime.Execute(@"return function()
                local function denied(fn,...)
                    local ok,err=pcall(fn,...)
                    assert(not ok and tostring(err):find('Global lifecycle permission required',1,true))
                end
                denied(Network.Recipes.spawn,{})
                denied(Network.Recipes.reclaim,'0')
                denied(Network.Recipes.releaseIdentity,'test')
                return true
            end", "restricted");
            var result = runtime.Scheduler.Start(function, invocation, true);
            Assert.That(result.Error, Is.Null);
            Assert.That(result.Result.Boolean, Is.True);
        }

        [Test]
        public void PreviousManifestIsAccepted()
        {
            Assert.DoesNotThrow(() => GameManifest.Parse(GameManifestTests.ValidJson.Replace("0.1.0", "0.19.14")));
        }
    }
}
