using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Qualifies portable generated equipment, native magazine state and scoped reconstruction.</summary>
    public sealed class CompletionTwoPriorityThreeInventoryTests
    {
        [UnityTest]
        public IEnumerator RecipesAndMagazineTransfer_PreserveReserveAndConfiguration()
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
                local owner=Resources.createScope('completion-two-p3')
                local function actor(x)
                    local value=await(Character.create({controller='ai',health=false,standardAbilities=false,firstPersonItems=true,
                        arms={{model='prefabs/priority-two-arms'}},inventory={collection='items/collections/horizen-sample',itemSetRule='items/rules/horizen-sample'},position=Vector3.new(x,10,0)},owner))
                    await(Time.nextFrame());await(Time.nextFrame());return value
                end
                local a,b,c=actor(0),actor(5),actor(10)
                local category=a.inventory:getCategories()[1].name
                local ammo=await(a.inventory:loadDefinition('items/definitions/sample-supplies'))
                local ammoB=await(b.inventory:loadDefinition('items/definitions/sample-supplies'))
                local ammoC=await(c.inventory:loadDefinition('items/definitions/sample-supplies'))
                local definition=a.inventory:createDefinition({id=7513,name='PortableRifle',capacity=1,categories={category}})
                local desc=a.inventory:exportDefinitionRecipe(definition)
                local second=b.inventory:importDefinitionRecipe(Data.decode(Data.encode(desc)))
                local third=c.inventory:importDefinitionRecipe(desc)
                local bad=Data.copy(desc);bad.capacity=2
                assert(not pcall(function() b.inventory:importDefinitionRecipe(bad) end))
                await(a.inventory:add(ammo,5));await(b.inventory:add(ammoB,3))
                local recipe=a.inventory:makeItemRecipe({definition=definition,slot=0,model='prefabs/priority-two-item',actions={{type='Shootable',ammo=ammo,clipSize=12,ammoDrop='Nothing'}}})
                assert(recipe.options.definition==7513 and type(recipe.options.actions[1].ammo)=='number')
                assert(a.inventory:validateItemRecipe(recipe) and b.inventory:validateItemRecipe(recipe))
                bad=Data.copy(recipe);bad.definitions={desc}
                assert(not pcall(function() b.inventory:validateItemRecipe(bad) end))
                await(a.inventory:createItemRecipe(recipe))
                local state=a.inventory:captureItemState(definition,0)
                state.actions[1].clipRemaining=7
                a.inventory:restoreItemState(definition,0,state)
                local badState=Data.copy(state);badState.actions[1].clipRemaining=13
                assert(not pcall(function() a.inventory:restoreItemState(definition,0,badState) end))
                assert(a.inventory:captureItemState(definition,0).actions[1].clipRemaining==7)
                local found=false
                for _,group in ipairs(a.combat:getItemModules(definition,0,0)) do
                    for _,module in ipairs(group.modules) do
                        if module.type=='HitscanShooter' then
                            a.combat:configureItemModule(definition,0,0,group.id,module.id,{Spread=2});found=true
                        end
                    end
                end
                assert(found)
                local saved=Data.decode(Data.encode(a.inventory:exportItemRecipe(definition,0,true)))
                assert(saved.state.actions[1].clipRemaining==7 and #saved.options.actions[1].modules>=1)
                local reserveA=a.inventory:getAmount(ammo);local reserveB=b.inventory:getAmount(ammoB)
                await(a.inventory:transferRecipeTo(b,definition,0))
                assert(a.inventory:getAmount(definition)==0 and b.inventory:getAmount(second)==1)
                assert(a.inventory:getAmount(ammo)==reserveA and b.inventory:getAmount(ammoB)==reserveB)
                assert(b.inventory:captureItemState(second,0).actions[1].clipRemaining==7)
                local badRecipe=Data.copy(saved);badRecipe.state.actions[1].clipSize=99
                assert(not pcall(function() await(c.inventory:createItemRecipe(badRecipe)) end))
                assert(c.inventory:getAmount(third)==0)
                await(c.inventory:createItemRecipe(saved))
                assert(c.inventory:captureItemState(third,0).actions[1].clipRemaining==7)
                local melee=c.inventory:createDefinition({id=7514,name='PortableBlade',capacity=1,category=category})
                await(c.inventory:createItem({definition=melee,slot=0,model='prefabs/completion-two-melee-hitbox',actions={{type='Melee',hitboxes={'Blade'},hitboxDensity=3}}}))
                local hitbox=false
                for _,group in ipairs(c.combat:getItemModules(melee,0,0)) do for _,module in ipairs(group.modules) do
                    if module.type=='RecipeHitboxCollision' then hitbox=true end
                end end
                assert(hitbox)
                Resources.close(owner)
                Log.info('completion-two priority three verified')
            end}", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 45;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("completion-two priority three verified"));
        }

        private sealed class TestLog : IGameLog
        {
            internal readonly List<string> Entries = new List<string>();
            internal readonly List<string> Errors = new List<string>();
            public void Info(string message) => Entries.Add(message);
            public void Warning(string message) => Debug.LogWarning(message);
            public void Error(string message) => Errors.Add(message);
        }
    }
}
