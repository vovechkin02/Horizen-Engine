using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using MoonSharp.Interpreter;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Horizen.Tests
{
    /// <summary>Exercises native entities and scoped Lua components through the actual game VM.</summary>
    public sealed class StageThreeRuntimeTests
    {
        private GameApplication game;
        private RecordingGameLog log;
        private FakeAssetProvider provider;

        [SetUp]
        public void SetUp()
        {
            log = new RecordingGameLog();
            provider = new FakeAssetProvider();
            game = new GameApplication(log, provider);
        }

        [TearDown]
        public void TearDown() => game.Dispose();

        [Test]
        public void Entity_TransformsHierarchyAndStaleHandles()
        {
            Start(@"return {main = function()
                local parent = Entity.create({name = 'hz-parent', position = Vector3.new(5, 0, 0)})
                local child = Entity.create({name = 'hz-child', parent = parent})
                child:setLocalPosition(Vector3.new(2, 0, 0))
                assert(child:getPosition().x == 7)
                assert(Transform.getPosition(child).x == 7)
                assert(child:getParent() == parent and parent:getChildren()[1] == child)
                assert(Entity.find(child:getId()) == child and Entity.findByName('hz-child') == child)
                assert(not pcall(parent.setParent, parent, child))
                assert(not pcall(child.setPosition, child, {x = 0/0, y = 1, z = 2}))
                assert(not pcall(Entity.destroy, {id = child.id}))
                parent:destroy()
                assert(not parent:isAlive() and not child:isAlive())
                assert(not pcall(child.getPosition, child))
                assert(Entity.find(child.id) == nil)
            end}");
            Frame();
            Running();
            Assert.That(GameObject.Find("hz-parent"), Is.Null);
            Assert.That(GameObject.Find("hz-child"), Is.Null);
        }

        [Test]
        public void NativeComponents_ValidatedPropertiesAndStableAliases()
        {
            Start(@"return {main = function()
                local entity = Entity.create({name = 'hz-collider'})
                local box = entity:addComponent('boxCollider')
                box:setProperty('size', Vector3.new(2, 3, 4))
                box:setTrigger(true)
                assert(box:getProperty('size').y == 3 and box:getProperty('isTrigger'))
                assert(Component.get(entity, 'boxCollider') == box)
                assert(not pcall(box.setProperty, box, 'size', Vector3.new(-1, 1, 1)))
                assert(not pcall(Component.add, entity, 'UnityEngine.Transform'))
                local body = Component.add(entity, 'rigidbody')
                body:setProperty('mass', 5)
                assert(body:getProperty('mass') == 5)
                box:remove(); assert(not box:isAlive())
                assert(not pcall(box.getProperty, box, 'size'))
            end}");
            Running();
        }

        [Test]
        public void ScriptInstances_LifecycleOrderingAndIndependentState()
        {
            Start(@"local module = {
                awake = function(self) self.count = 0; Log.info('awake:' .. self.config.name) end,
                onEnable = function(self) Log.info('enable:' .. self.config.name) end,
                start = function(self) Log.info('start:' .. self.config.name) end,
                update = function(self) self.count = self.count + 1 end,
                onDisable = function(self) Log.info('disable:' .. self.config.name) end,
                onDestroy = function(self) Log.info('destroy:' .. self.config.name) end }
                local a, b, first, second, frame
                return {main = function()
                    a = Entity.create(); b = Entity.create({active = false})
                    first = Entity.attachScript(a, 'test', module, {name = 'a'})
                    second = Entity.attachScript(b, 'test', module, {name = 'b'})
                    frame = 0
                end, update = function()
                    frame = frame + 1
                    if frame == 1 then
                        assert(Component.getScriptState(first).count == 1)
                        assert(Component.getScriptState(second).count == 0)
                        b:setActive(true)
                    elseif frame == 2 then
                        assert(Component.getScriptState(first).count == 2)
                        assert(Component.getScriptState(second).count == 1)
                        a:removeScript(first)
                    end
                end}");
            Frame(); Frame(); Frame();
            Running();
            Assert.That(log.Entries, Is.EqualTo(new[] { "awake:a", "enable:a", "start:a", "awake:b", "enable:b", "start:b", "disable:a", "destroy:a" }));
            game.Stop("test");
            Assert.That(log.Entries[log.Entries.Count - 1], Is.EqualTo("destroy:b"));
        }

        [Test]
        public void Events_AreDeferredOrderedAndScopeBound()
        {
            Start(@"return {main = function()
                local scope = Resources.createScope('listener')
                local entity = Entity.create()
                Events.on('ping', function(v) Log.info('first:' .. v); Events.emit('nested', v) end)
                Events.once('ping', function(v) Log.info('once:' .. v) end)
                Events.on('ping', function() Log.info('unexpected') end, scope)
                Events.on('nested', function(v) Log.info('nested:' .. v) end)
                entity:on('ping', function(v) Log.info('local:' .. v) end)
                entity:emit('ping', 'one'); Events.emit('ping', 'two'); Events.emit('ping', 'three')
                Resources.close(scope)
            end}");
            Assert.That(log.Entries, Is.Empty);
            Frame();
            Assert.That(log.Entries, Is.EqualTo(new[] { "local:one", "first:two", "once:two", "first:three" }));
            Frame();
            Assert.That(log.Entries, Is.EqualTo(new[] { "local:one", "first:two", "once:two", "first:three", "nested:two", "nested:three" }));
            Running();
        }

        [Test]
        public void ComponentRemoval_CancelsTasksAndSubscriptions()
        {
            Start(@"local entity, token, frame
                return {main = function()
                    entity = Entity.create()
                    token = Entity.attachScript(entity, 'test', {awake = function(self)
                        Events.on('ping', function() Log.info('unexpected event') end)
                        self.entity:on('ping', function() Log.info('unexpected local event') end)
                        Task.start(function() await(Time.wait(1)); Log.info('unexpected task') end)
                    end, onDestroy = function() Log.info('destroyed') end})
                    frame = 0
                end, update = function()
                    frame = frame + 1
                    if frame == 1 then
                        Component.removeScript(token); Events.emit('ping'); entity:emit('ping')
                    end
                end}");
            Frame(); Frame(); game.Tick(2, 2); Frame();
            Running();
            Assert.That(log.Entries, Is.EqualTo(new[] { "destroyed" }));
        }

        [Test]
        public void Spawn_TransfersLeaseAndReleasesOnDestruction()
        {
            var native = new GameObject("hz-addressable-fake");
            provider.Content["prefabs/test"] = native;
            try
            {
                Start(@"local entity
                    return {main = function()
                        entity = await(Entity.spawn('prefabs/test', {name = 'hz-spawned'}))
                        assert(entity:getName() == 'hz-spawned')
                    end, update = function() if entity:isAlive() then entity:destroy() end end}");
                Frame(); Frame();
                Running();
                Assert.That(provider.Releases, Is.EqualTo(1));
                game.Stop("test");
                Assert.That(provider.Releases, Is.EqualTo(1));
            }
            finally { if (native != null) Object.DestroyImmediate(native); }
        }

        [Test]
        public void ScriptLoad_UsesAddressableModuleCache()
        {
            provider.Content["scripts/optional_component"] = "return { start = function(self) Log.info(self.config.value) end }";
            Start(@"return {main = function()
                local e = Entity.create()
                await(e:addScript('optional_component', {value = 'loaded'}))
            end}");
            for (var i = 0; i < 12; i++) Frame();
            Running();
            Assert.That(log.Entries, Is.EqualTo(new[] { "loaded" }));
            Assert.That(provider.Releases, Is.EqualTo(1));
        }

        [Test]
        public void ComponentCallback_CannotYield()
        {
            Start(@"return {main = function()
                local e = Entity.create()
                Entity.attachScript(e, 'bad', {update = function() await(Time.nextFrame()) end})
            end}");
            Frame();
            Assert.That(game.State, Is.EqualTo(GameState.Faulted));
            Assert.That(log.Errors[0], Does.Contain("cannot yield"));
        }

        private void Start(string source, IReadOnlyDictionary<string, string> modules = null)
        {
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), source, "Test", true, modules);
        }

        private void Frame()
        {
            game.Tick(0.1, 0.1);
            game.Dispatch("update", DynValue.NewNumber(0.1));
        }

        private void Running() => Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
    }
}
