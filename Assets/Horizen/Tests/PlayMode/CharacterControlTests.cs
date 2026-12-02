using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using MoonSharp.Interpreter;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Exercises the actual native UCC APIs, not mocked Lua bindings.</summary>
    public sealed class CharacterControlTests
    {
        [UnityTest]
        public IEnumerator Character_ControlLifecycle_UsesNativeOperations()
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
            game.Start(GameManifest.Load(), @"local Game = {}
                local character, scope, started, stopped, effectStarted, effectStopped
                function Game.main()
                    scope = Resources.createScope('control-tests')
                    character = await(Character.create({id='control-test', controller='lua',
                        name='hz-control-test', health=false, standardAbilities=false,
                        position=Vector3.new(0,10,0)}, scope))
                    local other = await(Character.create({id='other', controller='ai', health=false, standardAbilities=false}, scope))
                    await(Time.nextFrame()); await(Time.nextFrame())
                    character:setGravity(8)
                    assert(character.locomotion:getProperty('gravity') == 8)
                    assert(not pcall(function() character.locomotion:setProperty('gravity', -1) end))
                    assert(not pcall(function() character:setProperty('SimulationIndex', 42) end))
                    assert(not pcall(function() character:setProperty('GravityDirection', Vector3.zero()) end))
                    character:setMass(70); assert(character:getMass() == 70)
                    assert(not pcall(function() character:getComponent('rigidbody'):setProperty('isKinematic', false) end))
                    assert(not pcall(function() character.abilities:add('System.IO.File') end))
                    local g = character.abilities:add('Generic', { StartType='Manual', StopType='Manual' })
                    local n = #character.abilities:getAll()
                    assert(not pcall(function() character.abilities:add('Generic', { NotAProperty=1 }) end))
                    assert(#character.abilities:getAll() == n)
                    local g2 = character.abilities:add('Generic', { StartType='Manual' })
                    character.abilities:reorder(g2, 1)
                    assert(g2:getIndex()==1 and g:getIndex()==2)
                    assert(not pcall(function() other.abilities:start(g) end))
                    started=0; stopped=0; effectStarted=0; effectStopped=0
                    character:on('abilityStarted', function(event) if event.type=='Generic' then started=started+1 end end)
                    character:on('abilityStopped', function(event) if event.type=='Generic' then stopped=stopped+1 end end)
                    assert(g:start() and g:isActive())
                    assert(g:stop(true) and not g:isActive())
                    character.abilities:remove(g)
                    assert(not pcall(function() g:isActive() end))
                    character.abilities:remove(g2)
                    local free = character.movementTypes:add('firstPersonFreeLook')
                    free:activate(); assert(free:isActive())
                    character:setMovementType('firstPersonCombat'); assert(not free:isActive())
                    character.movementTypes:remove(free)
                    character:on('effectStarted', function() effectStarted=effectStarted+1 end)
                    character:on('effectStopped', function() effectStopped=effectStopped+1 end)
                    local shake = character.effects:add('Shake', { Duration=10, Target='Character' })
                    assert(shake:start() and shake:isActive())
                    assert(shake:stop() and not shake:isActive())
                    character.effects:remove(shake)
                    assert(not pcall(function() shake:isActive() end))
                    character:setRootMotionEnabled(false)
                    assert(not character:getRootMotionEnabled())
                    character:addForce(Vector3.new(0,1,0), 1, false)
                    assert(not pcall(function() character:move(2,0) end))
                    assert(character:move(0,0.5))
                    character:stop()
                    character:teleport(Vector3.new(3,10,0))
                    assert(math.abs(character:getPosition().x-3)<0.01)
                end
                function Game.update()
                    assert(started==1 and stopped==1 and effectStarted==1 and effectStopped==1)
                    Resources.close(scope)
                    assert(not character:isAlive())
                    assert(not pcall(function() character:getVelocity() end))
                    Log.info('stage6 complete')
                    Game.update=nil
                end
                return Game", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 30;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            game.Dispatch("update", DynValue.NewNumber(Time.deltaTime));
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("stage6 complete"));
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
