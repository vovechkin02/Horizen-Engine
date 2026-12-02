using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Exercises real native state capture, independent reconstruction and explicit structural replacement.</summary>
    public sealed class CompletionThreePriorityTwoCharacterTests
    {
        [UnityTest]
        public IEnumerator LiveRecipeTracksEditsAndRestoresIndependentCharacter()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('completion3-p2')
                local recipe=Character.makeRecipe({id='c3p2-source',controller='ai',health=true,standardAbilities=false,position=Vector3.new(20,900,0)})
                recipe.customAbilities={{name='Lua/Charge',gate=false,stopWhenConditionLost=true,duration=5}}
                local actor=await(Character.createRecipe(recipe,owner));await(Time.nextFrame());await(Time.nextFrame())
                actor:setGravity(0)
                actor.locomotion:setProperty('MotorRotationSpeed',12)
                actor.health:setInvincible(true)
                actor.health:configureFallDamage(3,10,40,20)
                actor.respawn:configure(false,1,2)
                actor:setMass(3)
                local ability=actor.abilities:get('Lua/Charge')
                assert(not ability:conditionsMet() and not ability:start())
                ability:setGate(true);assert(ability:conditionsMet() and ability:start())
                ability:setGate(false)
                for i=1,30 do if not ability:isActive() then break end await(Time.nextFrame()) end
                assert(not ability:isActive())
                ability:setEnabled(false)
                assert(not actor.abilities:inspectInstallation('Use').canInstall)
                local report=Character.inspectNativeValues(actor);assert(report.configuration.locomotion.GravityAmount==0 and report.captured>0)
                local exported=Character.exportRecipe(actor)
                assert(exported.configuration.locomotion.GravityAmount==0 and exported.configuration.locomotion.MotorRotationSpeed==12)
                assert(exported.customAbilities[1].gate==false)
                local snapshot=Data.decode(Data.encode(Character.captureState(actor)))
                assert(Character.validateState(snapshot) and snapshot.mass==3 and snapshot.health.invincible)
                local copy=await(Character.restoreState(snapshot,{id='c3p2-copy',position=Vector3.new(30,900,0)},owner))
                assert(copy~=actor and copy:getMass()==3 and copy.health:isInvincible())
                assert(copy:getCharacterId()=='c3p2-copy' and copy.locomotion:getProperty('MotorRotationSpeed')==12)
                assert(not copy.abilities:get('Lua/Charge'):isEnabled() and not copy.abilities:get('Lua/Charge'):getGate())
                copy:setGravity(8);assert(actor.locomotion:getProperty('GravityAmount')==0)
                local bad=Data.copy(snapshot);bad.abilities[1].nativeType='Invalid.Type'
                assert(not pcall(function() await(Character.restoreState(bad,{id='c3p2-invalid'},owner)) end))
                assert(Character.find('c3p2-invalid')==nil and actor:isAlive())
                local graph=Behavior.compile({root={type='waitFrames',frames=300}},owner)
                local agent=Behavior.attach(actor,graph,nil,owner)
                assert(Character.setControllerMode(actor,'lua') and actor:getController()=='lua')
                assert(not agent:isAlive() and Character.find('c3p2-source')==actor)
                assert(not pcall(Character.setControllerMode,actor,'player'))
                local nextRecipe=Character.editRecipe(Character.exportRecipe(actor),{clear={'customAbilities'}})
                local rebuilt=await(Character.rebuildLive(actor,nextRecipe,{id='c3p2-rebuilt',capabilities='matching',position=Vector3.new(40,900,0)},owner))
                assert(rebuilt.abilities:get('Lua/Charge')==nil and rebuilt:getMass()==3 and actor.abilities:get('Lua/Charge')~=nil)
                Resources.close(owner);assert(not rebuilt:isAlive() and not actor:isAlive() and not copy:isAlive())
                Log.info('completion3 priority2 verified')
            end}");
        }

        [UnityTest, Explicit("Requires Setup Sample Game and rebuilt Addressables.")]
        public IEnumerator GeneratedLoadoutAndNativeControllerReplacement()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('c3p2-loadout')
                local actor=await(Character.create({controller='ai',health=false,standardAbilities=false,firstPersonItems=true,arms={{model='prefabs/priority-two-arms'}},inventory={collection='items/collections/horizen-sample',itemSetRule='items/rules/horizen-sample'},position=Vector3.new(20,900,0)},owner))
                await(Time.nextFrame());await(Time.nextFrame());actor:setGravity(0)
                local ammo=await(actor.inventory:loadDefinition('items/definitions/sample-supplies'))
                local category=actor.inventory:getCategories()[1].name
                local rifle=actor.inventory:createDefinition({id=7522,name='LiveRifle',capacity=1,categories={category}})
                await(actor.inventory:add(ammo,5))
                await(actor.inventory:createItem({definition=rifle,slot=0,model='prefabs/priority-two-item',actions={{type='Shootable',ammo=ammo,clipSize=12,ammoDrop='Nothing'}}}))
                local state=actor.inventory:captureItemState(rifle,0);state.actions[1].clipRemaining=7
                actor.inventory:restoreItemState(rifle,0,state)
                local player=await(Character.convertControllerLive(actor,{controller='player',input='input/horizen-sample',id='c3p2-player'},owner))
                assert(player:getController()=='player' and actor:getController()=='ai')
                assert(player.inventory:getAmount(7522)==1 and player.inventory:captureItemState(7522,0).actions[1].clipRemaining==7)
                local checkpoint=Character.captureState(player)
                assert(checkpoint.stacks[1].amount==5)
                local copy=await(Character.cloneLive(player,{id='c3p2-player-copy',position=Vector3.new(40,900,0)},owner))
                assert(copy.inventory:captureItemState(7522,0).actions[1].clipRemaining==7)
                assert(actor.inventory:captureItemState(rifle,0).actions[1].clipRemaining==7)
                Resources.close(owner)
                Log.info('completion3 priority2 verified')
            end}");
        }

        private static IEnumerator Run(string source)
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 65;
            while (EngineBootstrapper.Current == null || EngineBootstrapper.Current.State == GameState.Starting)
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline)); yield return null;
            }
            Assert.That(EngineBootstrapper.Current.State, Is.EqualTo(GameState.Running));
            var log = new TestLog();
            using var game = new GameApplication(log);
            game.BeginStartup(); game.Start(GameManifest.Load(), source, "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 125;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime); yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("completion3 priority2 verified"));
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
