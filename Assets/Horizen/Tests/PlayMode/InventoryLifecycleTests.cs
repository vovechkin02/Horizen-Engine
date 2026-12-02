using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Tests the actual UCC inventory and runtime item builder using sample Addressables.</summary>
    public sealed class InventoryLifecycleTests
    {
        [UnityTest]
        public IEnumerator Inventory_UsesNativeQuantitiesAndScopedDefinitions()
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
                local scope=Resources.createScope('inventory-tests')
                local options={controller='ai',health=false,standardAbilities=false,
                  inventory={collection='items/collections/horizen-sample',itemSetRule='items/rules/horizen-sample'},
                  position=Vector3.new(0,15,0)}
                local character=await(Character.create(options,scope))
                local other=await(Character.create(options,scope))
                await(Time.nextFrame()); await(Time.nextFrame())
                local inv=character.inventory
                assert(inv:isAvailable())
                local changes=0
                character:on('inventoryAmountChanged',function(event) changes=changes+1 end)
                local definition=await(inv:loadDefinition('items/definitions/sample-supplies'))
                assert(definition.id==7001 and definition.capacity==10)
                assert(inv:getDefinition(7001)==definition)
                assert(await(inv:add(definition,3))==3)
                assert(await(inv:add(definition,20))==7)
                assert(inv:getAmount(7001)==10)
                assert(not pcall(function() inv:remove(definition,-1) end))
                assert(not pcall(function() inv:getAmount({id=7001}) end))
                assert(not pcall(function() other.inventory:getAmount(definition) end))
                assert(inv:remove(definition,4)==4)
                assert(await(inv:setAmount(definition,5))==5)
                assert(inv:transferTo(other,definition,2)==2)
                assert(other.inventory:getAmount(7001)==2 and inv:getAmount(definition)==3)
                assert(await(inv:add(definition,2))==2)
                assert(inv:drop(definition,2).removed==0)
                local runtime=Item.createDefinition(character,{id=7002,name='LocalItem',capacity=4})
                assert(await(inv:add(runtime,2))==2)
                assert(other.inventory:getDefinition(7001)~=definition)
                assert(not pcall(function() other.inventory:getDefinition(7002) end))
                assert(not pcall(function() Item.createDefinition(character,{id=7002,name='Duplicate'}) end))
                inv:setDefaultLoadout({{item=definition,amount=3}})
                assert(inv:clear()==7 and #inv:getItems()==0)
                inv:loadDefaultLoadout(); assert(inv:getAmount(definition)==3)
                local physical=Item.createDefinition(character,{id=7003,name='LocalEquipment',capacity=1})
                local item=await(Item.create(character,{definition=physical,slot=0,animatorItemId=5}))
                assert(item.id==7003 and item.slot==0 and item.amount==1)
                assert(inv:getCharacterItem(physical,0).animatorItemId==5)
                assert(inv:createSet({name='LocalSet',items={{slot=0,item=physical}}})=='LocalSet')
                await(Time.nextFrame()); await(Time.nextFrame())
                local found=false
                for _,set in ipairs(inv:getSets()) do if set.name=='LocalSet' and set.valid then found=true end end
                assert(found)
                assert(inv:equip(physical,0,true))
                await(Time.nextFrame()); await(Time.nextFrame())
                assert(inv:getEquippedItem(0).id==7003)
                inv:unequipAll(true)
                await(Time.nextFrame()); await(Time.nextFrame())
                assert(changes>=5)
                Resources.close(scope)
                assert(not inv:isAvailable())
                assert(not pcall(function() inv:getAmount(definition) end))
                Log.info('stage7 complete')
            end}", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 30;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("stage7 complete"));
        }

        private sealed class TestLog : IGameLog
        {
            internal readonly List<string> Entries = new List<string>();
            internal readonly List<string> Errors = new List<string>();
            public void Info(string message) => Entries.Add(message);
            public void Warning(string message) => Entries.Add(message);
            public void Error(string message) => Errors.Add(message);
        }
    }
}
