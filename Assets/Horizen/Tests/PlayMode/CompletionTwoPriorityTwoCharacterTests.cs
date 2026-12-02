using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Qualifies recipe reconstruction, native custom capability lifecycles and controller rebuilding.</summary>
    public sealed class CompletionTwoPriorityTwoCharacterTests
    {
        [UnityTest]
        public IEnumerator RecipeRoundTripAndNativeCapabilities()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('completion2-recipe')
                local recipe=Character.makeRecipe({id='c2p2-original',controller='ai',name='hz-c2p2-original',health=false,standardAbilities=false})
                recipe.nativeAbilities={{type='Generic',properties={StartType='Manual',StopType='Manual'}}}
                recipe.customAbilities={{name='Lua/Charge',concurrent=true,allowPosition=false,duration=0.15,animatorIndex=2}}
                recipe.customEffects={{name='Lua/Flash',duration=0.1}}
                recipe.customMovementTypes={{name='Lua/SlowWalk',firstPerson=true,inputScale=0.5,facing='fixed'}}
                recipe.activeMovement='Lua/SlowWalk'
                recipe.configuration={locomotion={GravityAmount=8}}
                local original=await(Character.createRecipe(recipe,owner))
                assert(Character.find('c2p2-original')==original)
                assert(original.locomotion:getProperty('GravityAmount')==8)
                assert(original:getMovementType():getType()=='Lua/SlowWalk')
                local ability=original.abilities:get('Lua/Charge')
                local effect=original.effects:get('Lua/Flash')
                assert(ability:getCustomDefinition().allowPosition==false)
                assert(not pcall(function() ability:setProperty('StartType','Automatic') end))
                local starts=0;local stops=0
                original:on('abilityStarted',function(event) if event.type=='Lua/Charge' then starts=starts+1 end end)
                original:on('abilityStopped',function(event) if event.type=='Lua/Charge' then stops=stops+1 end end)
                assert(ability:start() and effect:start())
                await(Time.wait(0.5))
                assert(not ability:isActive() and not effect:isActive() and starts==1 and stops==1)
                local exported=Character.exportRecipe(original,{locomotion={'GravityAmount'}})
                assert(exported.spawn.id==nil and exported.customAbilities[1].name=='Lua/Charge')
                exported.spawn.id='c2p2-copy';exported.spawn.name='hz-c2p2-copy'
                local copy=await(Character.createRecipe(Data.decode(Data.encode(exported)),owner))
                assert(copy~=original and copy.locomotion:getProperty('GravityAmount')==8)
                assert(copy.abilities:get('Lua/Charge')~=ability)
                local info=Character.inspectConfiguration(copy)
                assert(info.source=='definition' and info.canExportRecipe)
                local converted=await(Character.convertController(copy,{controller='lua',id='c2p2-converted'},owner))
                assert(converted:getController()=='lua' and copy:getController()=='ai')
                assert(converted.abilities:get('Lua/Charge')~=nil)
                local bad=Character.makeRecipe({id='c2p2-bad',controller='ai',health=false,standardAbilities=false})
                bad.activeMovement='Lua/Missing'
                assert(not pcall(function() await(Character.createRecipe(bad,owner)) end))
                assert(Character.find('c2p2-bad')==nil)
                Resources.close(owner)
                assert(not original:isAlive() and not copy:isAlive() and not converted:isAlive())
                Log.info('completion2 priority2 verified')
            end}");
        }

        [UnityTest, Explicit("Requires Setup Sample Game and the sample Addressable InputActionAsset.")]
        public IEnumerator ControllerConversionCreatesIndependentPlayerAndAi()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('completion2-possession')
                local ai=await(Character.create({controller='ai',health=false,standardAbilities=false},owner))
                local player=await(Character.convertController(ai,{controller='player',input='input/horizen-sample',name='Converted Player'},owner))
                assert(player:getController()=='player' and ai:getController()=='ai')
                assert(Character.inspectConfiguration(player).controller=='player')
                local restored=await(Character.convertController(player,{controller='ai'},owner))
                assert(restored:getController()=='ai' and player:getController()=='player')
                Resources.close(owner)
                Log.info('completion2 priority2 verified')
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
            game.BeginStartup();
            game.Start(GameManifest.Load(), source, "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 50;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("completion2 priority2 verified"));
        }

        private sealed class TestLog : IGameLog
        {
            internal readonly List<string> Entries = new List<string>();
            internal readonly List<string> Errors = new List<string>();
            public void Info(string value) => Entries.Add(value);
            public void Warning(string value) { }
            public void Error(string value) => Errors.Add(value);
        }
    }
}
