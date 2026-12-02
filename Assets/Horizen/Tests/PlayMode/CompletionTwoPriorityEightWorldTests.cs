using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Native world reconstruction and server roster recovery fixtures.</summary>
    public sealed class CompletionTwoPriorityEightWorldTests
    {
        [UnityTest]
        public IEnumerator NativeCharacterAndBehaviorRestoreAgainstFreshStableReferences()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('source-world')
                local actor=await(Character.create({controller='ai',health=true,standardAbilities=false,position=Vector3.new(20,900,0)},owner))
                await(Time.nextFrame());await(Time.nextFrame())
                local objective=Entity.create({name='Objective'},owner)
                local graph=Behavior.compile({blackboard={target={type='entity'},score={type='integer',value=0}},root={type='waitFrames',frames=300}},owner)
                local agent=Behavior.attach(actor,graph,{start=false},owner)
                agent:set('target',objective);agent:set('score',12)
                local checkpoint=Data.decode(Data.encode(WorldArchive.capture({entities={actor=actor,objective=objective},data={round=3}})))
                Resources.close(owner);await(Time.nextFrame())
                local world=await(WorldArchive.restore(checkpoint))
                local restored=Behavior.get(world.entities.actor)
                assert(restored:get('target')==world.entities.objective and restored:get('score')==12)
                assert(world.data.round==3 and world.entities.actor:isAlive())
                local second=WorldArchive.capture({entities=world.entities})
                assert(second.entities.actor.behavior.checkpoint.blackboard.target.value=='objective')
                world:close();assert(not world.entities.actor:isAlive())
                Log.info('completion2 priority8 verified')
            end}");
        }

        [UnityTest, Explicit("Requires Setup Sample Game, rebuilt Addressables and an available NGO host port.")]
        public IEnumerator ServerRosterCheckpointRestoresNewCarriersAndAiReferences()
        {
            yield return Run(@"return {main=function()
                await(Network.registerPrefab('recipe','network/prefabs/recipe-carrier'))
                await(Network.startHost({port=18818,timeout=15}));await(Network.awaitReady())
                local function make(z)
                    return await(Network.Recipes.spawn({schema=1,carrier='recipe',character=Character.makeRecipe({controller='ai',health=true,standardAbilities=false,position=Vector3.new(20,900,z)})}))
                end
                local red,blue=make(0),make(5)
                local actor=Network.Recipes.getSimulation(red)
                local target=Network.Recipes.getSimulation(blue)
                local graph=Behavior.compile({blackboard={target={type='entity'}},root={type='waitFrames',frames=300}})
                local agent=Behavior.attach(actor,graph,{start=false})
                agent:set('target',target)
                local checkpoint=Network.Recipes.captureWorld({characters={red=red,blue=blue},data={round=2}})
                Network.Recipes.despawn(red);Network.Recipes.despawn(blue);await(Time.nextFrame())
                local restored=await(Network.Recipes.restoreWorld(checkpoint))
                assert(restored.data.round==2 and #Network.Recipes.getAll()==2)
                assert(Behavior.get(restored.simulations.red):get('target')==restored.simulations.blue)
                local invalid=Data.copy(checkpoint);invalid.characters.blue.blueprint.carrier='missing'
                assert(not pcall(Network.Recipes.restoreWorld,invalid) and #Network.Recipes.getAll()==2)
                await(Network.stop());assert(not restored.simulations.red:isAlive())
                Log.info('completion2 priority8 verified')
            end}");
        }

        [UnityTest, Explicit("Requires Setup Sample Game and rebuilt Addressables.")]
        public IEnumerator GeneratedLoadoutPreservesMagazineAndReserveInWorldArchive()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('archive-loadout')
                local actor=await(Character.create({controller='ai',health=false,standardAbilities=false,firstPersonItems=true,
                    arms={{model='prefabs/priority-two-arms'}},inventory={collection='items/collections/horizen-sample',itemSetRule='items/rules/horizen-sample'},position=Vector3.new(20,900,0)},owner))
                await(Time.nextFrame());await(Time.nextFrame())
                local ammo=await(actor.inventory:loadDefinition('items/definitions/sample-supplies'))
                local category=actor.inventory:getCategories()[1].name
                local item=actor.inventory:createDefinition({id=7518,name='ArchiveRifle',capacity=1,categories={category}})
                await(actor.inventory:add(ammo,5))
                await(actor.inventory:createItem({definition=item,slot=0,model='prefabs/priority-two-item',actions={{type='Shootable',ammo=ammo,clipSize=12,ammoDrop='Nothing'}}}))
                local state=actor.inventory:captureItemState(item,0);state.actions[1].clipRemaining=7
                actor.inventory:restoreItemState(item,0,state)
                local archive=WorldArchive.capture({entities={actor=actor}})
                Resources.close(owner);await(Time.nextFrame())
                local world=await(WorldArchive.restore(archive))
                local restored=world.entities.actor
                assert(restored.inventory:getAmount(7518)==1 and restored.inventory:captureItemState(7518,0).actions[1].clipRemaining==7)
                local saved=WorldArchive.capture({entities=world.entities})
                assert(saved.entities.actor.stacks[1].amount==5)
                world:close()
                Log.info('completion2 priority8 verified')
            end}");
        }

        private static IEnumerator Run(string source)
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
            game.BeginStartup(); game.Start(GameManifest.Load(), source, "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 125;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("completion2 priority8 verified"));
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
