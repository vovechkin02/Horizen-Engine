using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Qualifies native instance quantities, independent magazines, attachment authoring and persistent rules.</summary>
    public sealed class CompletionThreePriorityThreeInventoryTests
    {
        [UnityTest, Explicit("Requires Setup Sample Game and rebuilt Addressables with two native first-person slots.")]
        public IEnumerator IdentifiedItemsRoundTripAndTransferWithoutChangingSibling()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('identified-inventory')
                local function make(x)
                    local actor=await(Character.create({controller='ai',health=false,standardAbilities=false,firstPersonItems=true,arms={{model='prefabs/completion-three-dual-slot-arms'}},inventory={collection='items/collections/horizen-sample',itemSetRule='items/rules/horizen-sample'},position=Vector3.new(x,20,0)},owner))
                    await(Time.nextFrame());await(Time.nextFrame());return actor
                end
                local a,b=make(20),make(25)
                assert(a.inventory:getSlotCount()>=2)
                local ammo=await(a.inventory:loadDefinition('items/definitions/sample-supplies'))
                local ammoB=await(b.inventory:loadDefinition('items/definitions/sample-supplies'))
                local def=a.inventory:createDefinition({id=7523,name='PhysicalRifle',capacity=2,categories={a.inventory:getCategories()[1].name}})
                local defB=b.inventory:importDefinitionRecipe(a.inventory:exportDefinitionRecipe(def))
                local function spec(slot,key)
                    return {definition=def,slot=slot,instanceId=key,model='prefabs/priority-two-item',actions={{type='Shootable',ammo=ammo,clipSize=12,ammoDrop='Nothing'}}}
                end
                await(a.inventory:createInstance(spec(0,'left')))
                await(a.inventory:createInstance(spec(1,'right')))
                assert(a.inventory:getAmount(def)==2 and #a.inventory:getInstances()==2)
                local left=a.inventory:captureInstance('left');left.actions[1].clipRemaining=3
                local right=a.inventory:captureInstance('right');right.actions[1].clipRemaining=9
                assert(a.inventory:restoreInstance('left',left) and a.inventory:restoreInstance('right',right))
                assert(not pcall(function() a.inventory:restoreInstance('right',left) end))
                assert(not pcall(function() a.inventory:remove(def,1) end))
                assert(not pcall(function() await(a.inventory:createInstance(spec(1,'another'))) end))
                assert(not pcall(function() await(a.inventory:add(def,1)) end))
                a.inventory:createSet({name='PhysicalPair',group=0,items={{slot=0,item=def},{slot=1,item=def}}})
                local checkpoint=Data.decode(Data.encode(Character.captureState(a)))
                assert(#checkpoint.items==2 and #checkpoint.itemRules==1)
                local cloned=await(Character.restoreState(checkpoint,{id='physical-clone',position=Vector3.new(30,20,0)},owner))
                assert(cloned.inventory:captureInstance('left').actions[1].clipRemaining==3)
                assert(cloned.inventory:captureInstance('right').actions[1].clipRemaining==9)
                assert(#Character.captureState(cloned).itemRules==1)
                local reserveA=a.inventory:getAmount(ammo);local reserveB=b.inventory:getAmount(ammoB)
                await(a.inventory:transferInstanceTo(b,'left'))
                assert(a.inventory:getAmount(def)==1 and b.inventory:getAmount(defB)==1)
                assert(a.inventory:captureInstance('right').actions[1].clipRemaining==9 and b.inventory:captureInstance('left').actions[1].clipRemaining==3)
                assert(a.inventory:getAmount(ammo)==reserveA and b.inventory:getAmount(ammoB)==reserveB)
                assert(not pcall(function() a.inventory:getInstance('left') end))
                assert(a.inventory:removeInstance('right') and a.inventory:getAmount(def)==0)
                Resources.close(owner);Log.info('completion3 priority3 verified')
            end}");
        }

        [UnityTest, Explicit("Requires Setup Sample Game and rebuilt Addressables.")]
        public IEnumerator AttachmentRecipeOverridesAndMagicConfigurationAreNative()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('attachment-authoring')
                local a=await(Character.create({controller='ai',health=false,standardAbilities=false,firstPersonItems=true,arms={{model='prefabs/priority-two-arms'}},inventory={collection='items/collections/horizen-sample',itemSetRule='items/rules/horizen-sample'}},owner))
                await(Time.nextFrame());await(Time.nextFrame())
                local ammo=await(a.inventory:loadDefinition('items/definitions/sample-supplies'))
                local def=a.inventory:createDefinition({id=7524,name='AttachmentRifle',capacity=1,categories={a.inventory:getCategories()[1].name}})
                local original=a.inventory:makeItemRecipe({definition=def,slot=0,model='prefabs/priority-two-item',actions={{type='Shootable',ammo=ammo,spread=6,damage=10,clipSize=12}}})
                local attached=a.inventory:applyAttachmentRecipe(original,{visual={prefab='prefabs/priority-two-item',path='FirePoint',perspective='first'},overrides={{action=0,properties={spread=2,damage=15}}}})
                assert(original.options.actions[1].spread==6 and attached.options.actions[1].spread==2 and #attached.options.attachments==1)
                assert(not pcall(function() a.inventory:applyAttachmentRecipe(original,{visual={prefab='prefabs/priority-two-item'},overrides={{action=0,properties={absorption=0.5}}}}) end))
                local edited=a.inventory:editItemRecipe(attached,{name='Updated'})
                await(a.inventory:createItemRecipe(edited))
                local found=false
                for _,group in ipairs(a.combat:getItemModules(def,0,0)) do for _,module in ipairs(group.modules) do if module.type=='HitscanShooter' then found=true end end end
                assert(found)
                local wand=a.inventory:createDefinition({id=7525,name='SphereWand',capacity=1,categories={a.inventory:getCategories()[1].name}})
                local magic=a.inventory:makeItemRecipe({definition=wand,slot=0,model='prefabs/priority-two-item',actions={{type='Magic',magicMode='SphereCast',radius=0.5,magicMaxHits=8,magicLayers=-1,magicTrigger='Ignore'}}})
                assert(a.inventory:validateItemRecipe(magic))
                await(a.inventory:createItemRecipe(magic))
                local saved=a.inventory:exportItemRecipe(wand,0,false)
                assert(saved.options.actions[1].magicMode=='SphereCast')
                Resources.close(owner);Log.info('completion3 priority3 verified')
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
            Assert.That(log.Entries, Does.Contain("completion3 priority3 verified"));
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
