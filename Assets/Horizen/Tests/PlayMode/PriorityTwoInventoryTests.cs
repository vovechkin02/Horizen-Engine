using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Exercises native construction and validation with the generated sample fixtures.</summary>
    public sealed class PriorityTwoInventoryTests
    {
        [UnityTest]
        public IEnumerator RuntimeActions_BuildAndExposeNativeModules()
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
                local owner=Resources.createScope('priority-two-test')
                local c=await(Character.create({controller='ai',health=false,standardAbilities=false,firstPersonItems=true,
                    arms={{model='prefabs/priority-two-arms'}},inventory={collection='items/collections/horizen-sample',itemSetRule='items/rules/horizen-sample'},position=Vector3.new(0,10,0)},owner))
                await(Time.nextFrame()); await(Time.nextFrame())
                local inv=c.inventory
                local categories=inv:getCategories(); assert(#categories>=1)
                local ammo=await(inv:loadDefinition('items/definitions/sample-supplies'))
                local definition=Item.createDefinition(c,{id=7511,name='RuntimeActionFixture',capacity=1,categories={categories[1].name}})
                assert(inv:getDefinitionInfo(definition)['local'])
                assert(not pcall(Item.create,c,{definition=definition,slot=0,model='prefabs/priority-two-item',actions={{type='Throwable'}}}))
                assert(inv:getAmount(definition)==0)
                local item=await(Item.create(c,{definition=definition,slot=0,model='prefabs/priority-two-item',actions={
                    {type='Shootable',ammo=ammo,projectile='prefabs/priority-two-projectile',speed=20},
                    {type='Melee',radius=1,damage=3},
                    {type='Magic',range=8,damage=4}
                }}))
                assert(item.amount==1)
                local actions=c.combat:getItemActions(definition,0)
                assert(#actions==3 and actions[1].type=='ShootableAction' and actions[2].type=='MeleeAction' and actions[3].type=='MagicAction')
                local found=false
                for _,group in ipairs(c.combat:getItemModules(definition,0,0)) do
                    for _,module in ipairs(group.modules) do
                        if module.type=='ProjectileShooter' then
                            found=true
                            assert(c.combat:configureItemModule(definition,0,0,group.id,module.id,{Spread=2}))
                        end
                    end
                end
                assert(found)
                assert(not pcall(inv.pickupNearest,inv,1000))
                Resources.close(owner)
                assert(not inv:isAvailable())
                Log.info('priority-two construction complete')
            end}", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 40;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("priority-two construction complete"));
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
