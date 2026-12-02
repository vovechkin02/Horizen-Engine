using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Exercises live NGO carrier creation, native item reconstruction, checkpoint state and cleanup.</summary>
    public sealed class CompletionTwoPriorityFiveNetworkTests
    {
        [UnityTest]
        public IEnumerator HostRecipeRoundTripKeepsPrivateStateOffObserverData()
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 65;
            while (EngineBootstrapper.Current == null || EngineBootstrapper.Current.State == GameState.Starting)
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline)); yield return null;
            }
            Assert.That(EngineBootstrapper.Current.State, Is.EqualTo(GameState.Running));
            var log = new TestLog();
            using var game = new GameApplication(log);
            game.BeginStartup();
            game.Start(GameManifest.Load(), @"return {main=function()
                local owner=Resources.createScope('recipe-source')
                local options={controller='ai',standardAbilities=false,health=false,firstPersonItems=true,
                    arms={{model='prefabs/priority-two-arms'}},inventory={collection='items/collections/horizen-sample',itemSetRule='items/rules/horizen-sample'},position=Vector3.new(20,10,0)}
                local source=await(Character.create(options,owner))
                await(Time.nextFrame());await(Time.nextFrame())
                local ammo=await(source.inventory:loadDefinition('items/definitions/sample-supplies'))
                local category=source.inventory:getCategories()[1].name
                local gun=source.inventory:createDefinition({id=7515,name='RecipeRifle',capacity=1,categories={category}})
                await(source.inventory:add(ammo,5))
                local item=source.inventory:makeItemRecipe({definition=gun,slot=0,model='prefabs/priority-two-item',actions={{type='Shootable',ammo=ammo,clipSize=12,ammoDrop='Nothing'}}})
                await(source.inventory:createItemRecipe(item))
                local state=source.inventory:captureItemState(gun,0);state.actions[1].clipRemaining=7
                source.inventory:restoreItemState(gun,0,state)
                item=source.inventory:exportItemRecipe(gun,0,true)
                local stack={definition=source.inventory:exportDefinitionRecipe(ammo),amount=5}
                local blueprint={schema=1,carrier='recipe',character=Character.makeRecipe(options),items={item},stacks={stack}}
                Resources.close(owner)
                await(Network.registerPrefab('recipe','network/prefabs/recipe-carrier'))
                assert(await(Network.startHost({port=18815,timeout=10})).role=='host')
                assert(await(Network.awaitReady()))
                assert(not pcall(Network.spawn,'recipe'))
                local carrier=await(Network.Recipes.spawn(blueprint))
                assert(Network.Characters.canWrite(carrier))
                assert(#Network.Recipes.getAll()==1)
                local public=Network.Recipes.getRecipe(carrier)
                assert(public.items[1].state==nil and public.stacks==nil and public.attributes==nil)
                assert(Network.Recipes.getSnapshot(carrier).ready)
                local actor=Network.Recipes.getSimulation(carrier)
                assert(actor:isAlive() and actor.inventory:getAmount(7515)==1)
                local position=actor:getPosition()
                assert(not pcall(actor.setPosition,actor,Vector3.new(999,999,999)))
                assert(not pcall(actor.setActive,actor,false))
                assert(not pcall(actor.setName,actor,'Unauthorized'))
                assert(not pcall(Entity.destroy,actor))
                assert(not pcall(Entity.attachScript,actor,'blocked',{}))
                local teleport=actor.teleport
                assert(not pcall(teleport,actor,Vector3.new(999,999,999)))
                assert(actor:isAlive() and actor:getPosition().x==position.x)
                assert(Network.Characters.teleport(carrier,position))
                local checkpoint=Network.Recipes.capture(carrier)
                assert(checkpoint.items[1].state.actions[1].clipRemaining==7 and checkpoint.stacks[1].amount==5)
                assert(not pcall(function() actor.inventory:createDefinition({id=99,name='Denied',capacity=1}) end))
                assert(not pcall(Network.changeOwnership,carrier,'0'))
                assert(Network.Recipes.despawn(carrier))
                assert(not actor:isAlive())
                await(Time.nextFrame())
                local restored=await(Network.Recipes.spawn(Data.decode(Data.encode(checkpoint))))
                assert(Network.Recipes.capture(restored).items[1].state.actions[1].clipRemaining==7)
                assert(Network.Recipes.getSnapshot(restored).ready)
                local restoredActor=Network.Recipes.getSimulation(restored)
                assert(await(Network.stop()))
                assert(not restoredActor:isAlive())
                Log.info('priority5 recipe host complete')
            end}", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 120;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime); yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("priority5 recipe host complete"));
        }

        private sealed class TestLog : IGameLog
        {
            internal readonly List<string> Entries = new List<string>();
            internal readonly List<string> Errors = new List<string>();
            public void Info(string message) => Entries.Add(message);
            public void Warning(string message) { }
            public void Error(string message) => Errors.Add(message);
        }
    }
}
