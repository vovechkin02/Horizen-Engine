using System;
using System.Reflection;
using Horizen.Assets;
using Horizen.Configuration;
using Horizen.Core;
using Horizen.Events;
using Horizen.Lifetimes;
using Horizen.Scripting;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Integration regressions for API contracts, guarded lifetimes and resource cancellation.</summary>
    public sealed class PriorityTenRuntimeTests
    {
        [Test]
        public void RuntimeContractsMatchNativeArityAndHandleIdentity()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local contracts=Diagnostics.getApiContracts()
                assert(contracts.Entity.create.arityKnown)
                assert(contracts.Log.info.minArgs==1 and contracts.Log.info.maxArgs==1)
                assert(contracts.Network['Variables.resync'].arityKnown)
                assert(contracts.globals.await.minArgs==1)
                assert(contracts.Modules.load.kind=='lua' and not contracts.Modules.load.arityEnforced)
                assert(contracts.Transform.translate.minArgs==2 and contracts.Transform.translate.maxArgs==3)
                assert(Diagnostics.getApiContracts('Save').write.arityKnown)
                assert(Diagnostics.getApiContracts('NoSuchModule')==nil)
                local owner=Resources.createScope('contract-test')
                local entity=Entity.create({name='contract'},owner)
                local methods=Diagnostics.describeHandle(entity)
                assert(methods.getPosition.minArgs==1 and methods.setPosition.maxArgs==2)
                assert(not pcall(entity.setPosition,entity))
                local saved=entity.getPosition
                entity.getPosition=function() return 1 end
                assert(not Diagnostics.describeHandle(entity).getPosition.arityKnown)
                entity.getPosition=saved
                assert(Diagnostics.describeHandle(entity).getPosition.arityKnown)
                contracts.Log.info.minArgs=99
                assert(Diagnostics.getApiContracts('Log').info.minArgs==1)
                local cycle={};cycle.self=cycle;cycle.method=function() end
                assert(not Diagnostics.describeHandle(cycle).method.arityKnown)
                Resources.close(owner)
                assert(not entity:isAlive())
            end}", "Test", true);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }

        [Test]
        public void PendingAssetOperationCancelsWhenGuardExpiresAndReleasesOnce()
        {
            var script = new Script();
            using var root = new ResourceScope("game");
            using var guarded = root.CreateChild("guarded");
            using var scheduler = new LuaScheduler(script, 10000);
            var active = true;
            SetGuard(guarded, () => active);
            var provider = new FakeAssetProvider { AutoComplete = false };
            provider.Content["asset"] = "text";
            var assets = new AssetService(script, scheduler, provider, 10, root);
            var operation = assets.Load("asset", "text", guarded);
            scheduler.TickUpdate(0.1, 0.1);
            Assert.That(provider.Requests.Count, Is.EqualTo(1));
            Assert.That(operation.IsDone, Is.False);
            active = false;
            scheduler.TickUpdate(0.1, 0.1);
            Assert.That(operation.Error, Is.Not.Null);
            Assert.That(provider.Releases, Is.EqualTo(1));
            guarded.Dispose();
            Assert.That(provider.Releases, Is.EqualTo(1));
        }

        [Test]
        public void OperationPollingPropagatesScopeAndEventsRejectExpiredGuards()
        {
            var script = new Script();
            using var root = new ResourceScope("game");
            using var child = root.CreateChild("child");
            using var scheduler = new LuaScheduler(script, 10000);
            var active = true;
            SetGuard(child, () => active);
            var executed = 0;
            var operation = scheduler.CreateOperation(child, op =>
            {
                Assert.That(scheduler.CurrentScope, Is.SameAs(child));
                op.Complete(DynValue.True);
            });
            scheduler.TickUpdate(0.1, 0.1);
            Assert.That(operation.Error, Is.Null);
            Assert.That(scheduler.CurrentScope, Is.Null);
            using var bus = new LuaEventBus(script, (owner, callback, args) => executed++);
            bus.Subscribe("test", script.LoadString("return true"), child);
            bus.Emit("test", DynValue.Nil);
            active = false;
            bus.Dispatch();
            Assert.That(executed, Is.Zero);
        }

        [Test]
        public void IsolatedCallbackCannotSelectUnrelatedScopes()
        {
            using var root = new ResourceScope("game");
            using var isolated = root.CreateChild("isolated");
            using var child = isolated.CreateChild("child");
            using var sibling = root.CreateChild("sibling");
            SetGuard(isolated, () => true);
            typeof(ResourceScope).GetProperty("RestrictScopeAccess", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(isolated, true);
            var method = typeof(ResourceScope).GetMethod("AllowsScope", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method.Invoke(child, new object[] { root }), Is.False);
            Assert.That(method.Invoke(child, new object[] { sibling }), Is.False);
            Assert.That(method.Invoke(child, new object[] { child }), Is.True);
        }

        [Test]
        public void GuardedLuaTasksCannotEscapeIntoExplicitUnrelatedScope()
        {
            using var root = new ResourceScope("game");
            using var runtime = new LuaRuntime(GameManifest.Parse(GameManifestTests.ValidJson), new RecordingGameLog(), _ => { }, root, new FakeAssetProvider());
            runtime.Execute("outside = Resources.createScope('outside')", "test");
            using var isolated = root.CreateChild("isolated");
            typeof(ResourceScope).GetProperty("RestrictScopeAccess", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(isolated, true);
            var function = runtime.Execute(@"return function()
                assert(not pcall(Resources.createScope,'escape',outside))
                assert(not pcall(Task.start,function() end,outside))
                assert(not pcall(Resources.close,outside))
                assert(not Resources.isClosed(outside))
                local own=Resources.createScope('owned')
                Resources.close(own)
                return true
            end", "test");
            var operation = runtime.Scheduler.Start(function, isolated, true);
            Assert.That(operation.Error, Is.Null);
            Assert.That(operation.Result.Boolean, Is.True);
        }

        [Test]
        public void AsyncStartupReceivesDeferredEventsBeforeFrameCallbacks()
        {
            var log = new RecordingGameLog();
            var provider = new FakeAssetProvider();
            provider.Content["text/startup"] = "ready";
            using var game = new GameApplication(log, provider);
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"local ready=false
                return {main=function()
                    local owner=Resources.createScope('startup')
                    Events.once('ready',function(value) ready=value=='ready' end,owner)
                    Task.start(function()
                        local text=await(Assets.load('text/startup','text'))
                        Events.emit('ready',Assets.getText(text))
                        Assets.release(text)
                    end,owner)
                    for i=1,20 do if ready then break end await(Time.nextFrame()) end
                    assert(ready)
                    Resources.close(owner)
                end, update=function() assert(ready) end}", "Test", true);
            for (var i = 0; i < 30 && game.State == GameState.Starting; i++)
            {
                game.Tick(0.1, 0.1);
                game.Dispatch("update", DynValue.NewNumber(0.1));
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(provider.Releases, Is.EqualTo(1));
        }

        [Test]
        public void EveryAdvertisedBehaviorTypeHasADescriptor()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local types=Behavior.getTypes()
                assert(#types>512)
                for index,name in ipairs(types) do
                    local descriptor=Behavior.describeTask(name)
                    assert(type(descriptor)=='table' and type(descriptor.args)=='table',name)
                    if index%32==0 then await(Time.nextFrame()) end
                end
                local flow=Behavior.describeTask('Composites/Sequence')
                assert(flow.canonical=='sequence' and flow.fields.children.required)
                assert(Behavior.describeTask('nativeSubgraph').offlineOnly)
                assert(not pcall(Behavior.describeTask,'Missing/Task'))
            end}", "Test", true);
            for (var i = 0; i < 100 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }

        [Test]
        public void PreviousPriorityManifestRemainsAccepted()
        {
            Assert.DoesNotThrow(() => GameManifest.Parse(GameManifestTests.ValidJson.Replace("0.1.0", "0.19.9")));
        }

        private static void SetGuard(ResourceScope scope, Func<bool> guard)
        {
            typeof(ResourceScope).GetProperty("ScriptExecutionGuard", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(scope, guard);
        }
    }
}
