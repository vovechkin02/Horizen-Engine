using System;
using System.Reflection;
using Horizen.Assets;
using Horizen.Configuration;
using Horizen.Core;
using Horizen.Events;
using Horizen.Lifetimes;
using Horizen.Scripting;
using MoonSharp.Interpreter;
using NUnit.Framework;
using UnityEngine;

namespace Horizen.Tests
{
    /// <summary>Exercises cached receivers, hierarchy boundaries, staging and deferred publication.</summary>
    public sealed class CompletionThreePriorityOneTests
    {
        private const BindingFlags Internal = BindingFlags.Instance | BindingFlags.NonPublic;

        private static void Restrict(ResourceScope scope) => typeof(ResourceScope).GetProperty("RestrictScopeAccess", Internal).SetValue(scope, true);

        [Test]
        public void RestrictedInvocationCannotWriteCachedHandlesOrReparentAcrossScopes()
        {
            using var root = new ResourceScope("game");
            using var runtime = new LuaRuntime(GameManifest.Parse(GameManifestTests.ValidJson), new RecordingGameLog(), _ => { }, root, new FakeAssetProvider());
            runtime.Execute(@"outside=Entity.create({name='authority-outside'})
                native=outside:addComponent('rigidbody')
                body=Physics.getBody(outside)
                token=Entity.attachScript(outside,'test',{})
                setter=outside.setPosition
                nativeSetter=native.setProperty
                bodySetter=body.setMass
                globalEmit=Events.emit
                serverDamage=Network.Characters.damage
                variableSet=Network.Variables.set", "setup");
            using var invocation = root.CreateChild("isolated");
            Restrict(invocation);
            var callback = runtime.Execute(@"return function()
                local function deny(fn,...) assert(not pcall(fn,...)) end
                deny(setter,outside,Vector3.new(5,0,0))
                deny(outside.setName,outside,'changed')
                deny(outside.setActive,outside,false)
                deny(nativeSetter,native,'mass',7)
                deny(bodySetter,body,7)
                deny(Component.setScriptEnabled,token,false)
                deny(Component.getScriptState,token)
                deny(globalEmit,'character.created',outside)
                local ok,err=pcall(serverDamage,outside,1)
                assert(not ok and tostring(err):find('Server gameplay permission required',1,true))
                ok,err=pcall(variableSet,'score',1)
                assert(not ok and tostring(err):find('Server gameplay permission required',1,true))
                local own=Entity.create({name='own'})
                deny(own.setParent,own,outside,false)
                deny(outside.setParent,outside,own,false)
                own:setPosition(Vector3.new(2,0,0))
                assert(own:getPosition().x==2)
                local ownBody=own:addComponent('rigidbody')
                Physics.getBody(own):setMass(4)
                assert(ownBody:getProperty('mass')==4)
                own:destroy()
                return true
            end", "restricted");
            var operation = runtime.Scheduler.Start(callback, invocation, true);
            Assert.That(operation.Error, Is.Null);
            Assert.That(operation.Result.Boolean, Is.True);
            Assert.That(runtime.Execute("return outside:getPosition().x==0 and body:getMass()==1 and outside:isActive()", "verify").Boolean, Is.True);
        }

        [Test]
        public void NativeRecipeBoundaryRejectsRootChildAndAncestorMutation()
        {
            using var root = new ResourceScope("game");
            using var runtime = new LuaRuntime(GameManifest.Parse(GameManifestTests.ValidJson), new RecordingGameLog(), _ => { }, root, new FakeAssetProvider());
            runtime.Execute(@"parent=Entity.create({name='authority-parent'})
                actor=Entity.create({name='authority-recipe',parent=parent})
                child=Entity.create({name='authority-child',parent=actor})
                unrelated=Entity.create({name='authority-local'})
                collider=child:addComponent('boxCollider')
                cached=child.setPosition", "setup");
            var actor = GameObject.Find("authority-recipe");
            var marker = typeof(LuaRuntime).Assembly.GetType("Horizen.Networking.Characters.RecipeSimulationBoundary", true);
            actor.AddComponent(marker);
            var result = runtime.Execute(@"local function deny(fn,...) assert(not pcall(fn,...)) end
                deny(actor.setPosition,actor,Vector3.new(5,0,0))
                deny(cached,child,Vector3.new(5,0,0))
                deny(child.setParent,child,nil,false)
                deny(parent.setActive,parent,false)
                deny(parent.destroy,parent)
                deny(collider.setProperty,collider,'enabled',false)
                deny(unrelated.setParent,unrelated,child,false)
                deny(Entity.attachScript,actor,'bad',{})
                assert(actor:isAlive() and child:isAlive() and parent:isAlive())
                unrelated:setName('still-local')
                return unrelated:getName()=='still-local'", "boundary");
            Assert.That(result.Boolean, Is.True);
        }

        [Test]
        public void StagedEntitiesAreHiddenUntilExplicitPublication()
        {
            using var root = new ResourceScope("game");
            using var runtime = new LuaRuntime(GameManifest.Parse(GameManifestTests.ValidJson), new RecordingGameLog(), _ => { }, root, new FakeAssetProvider());
            var service = runtime.Entities;
            var create = service.GetType().GetMethod("Create", Internal);
            var record = create.Invoke(service, new object[] { "authority-staged", root, true, false });
            var flag = record.GetType().GetField("PendingPublication", Internal);
            Assert.That(runtime.Execute("return #Entity.getAll()==0 and Entity.findByName('authority-staged')==nil", "hidden").Boolean, Is.True);
            flag.SetValue(record, false);
            Assert.That(runtime.Execute("return #Entity.getAll()==1 and Entity.findByName('authority-staged')~=nil", "published").Boolean, Is.True);
        }

        [Test]
        public void ShutdownDeniesMutationButAllowsReadAndNativeCleanup()
        {
            using var root = new ResourceScope("game");
            using var runtime = new LuaRuntime(GameManifest.Parse(GameManifestTests.ValidJson), new RecordingGameLog(), _ => { }, root, new FakeAssetProvider());
            runtime.Execute("e=Entity.create({name='authority-shutdown'}); c=e:addComponent('boxCollider'); cached=e.setActive", "setup");
            typeof(LuaRuntime).GetMethod("BeginShutdown", Internal).Invoke(runtime, null);
            var result = runtime.Execute(@"assert(e:isAlive() and e:isActive())
                assert(not pcall(cached,e,false))
                assert(not pcall(c.setProperty,c,'enabled',false))
                assert(not pcall(Events.emit,'ignored'))
                return e:isActive()", "shutdown");
            Assert.That(result.Boolean, Is.True);
        }

        [Test]
        public void TransferredInstanceAliasCannotReleaseEntityOwnedLease()
        {
            var provider = new FakeAssetProvider();
            var instance = new GameObject("authority-instance");
            provider.Content["prefabs/authority-instance"] = instance;
            try
            {
                using var root = new ResourceScope("game");
                using var runtime = new LuaRuntime(GameManifest.Parse(GameManifestTests.ValidJson), new RecordingGameLog(), _ => { }, root, provider);
                var callback = runtime.Execute(@"return function()
                    local asset=await(Assets.instantiate('prefabs/authority-instance'))
                    local entity=Entity.fromInstance(asset)
                    assert(not pcall(Assets.release,asset))
                    assert(not pcall(Assets.releaseInstance,asset))
                    assert(entity:isAlive() and not Assets.isReleased(asset))
                    entity:destroy()
                    assert(Assets.isReleased(asset) and not entity:isAlive())
                    return true
                end", "transfer");
                var operation = runtime.Scheduler.Start(callback, root, true);
                for (var i = 0; i < 30 && !operation.IsDone; i++) runtime.Scheduler.TickUpdate(0.1, 0.1);
                Assert.That(operation.Error, Is.Null);
                Assert.That(operation.Result.Boolean, Is.True);
                Assert.That(provider.Releases, Is.EqualTo(1));
            }
            finally { if (instance != null) UnityEngine.Object.DestroyImmediate(instance); }
        }

        [Test]
        public void DeferredEventBatchDoesNotPartiallyPublishWhenCapacityIsInsufficient()
        {
            var script = new Script();
            using var root = new ResourceScope("game");
            var delivered = 0;
            using var bus = new LuaEventBus(script, (_, _, _) => delivered++);
            var function = script.DoString("return function(value) end");
            bus.Subscribe("test", function, root);
            for (var i = 0; i < 1023; i++) bus.Emit("test", DynValue.Nil);
            var method = typeof(LuaEventBus).GetMethod("EmitBatch", Internal);
            var failure = Assert.Throws<TargetInvocationException>(() => method.Invoke(bus, new object[] { new[] { ("test", DynValue.Nil), ("test", DynValue.Nil) } }));
            Assert.That(failure.InnerException, Is.TypeOf<ScriptRuntimeException>());
            bus.Dispatch();
            Assert.That(delivered, Is.EqualTo(1023));
        }
    }
}
