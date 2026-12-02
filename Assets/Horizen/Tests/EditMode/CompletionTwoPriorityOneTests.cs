using System;
using System.Reflection;
using Horizen.Assets;
using Horizen.Configuration;
using Horizen.Core;
using Horizen.Lifetimes;
using Horizen.Scripting;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Regression coverage for centralized lifecycle policy and cancellation.</summary>
    public sealed class CompletionTwoPriorityOneTests
    {
        private static void Restrict(ResourceScope scope)
        {
            typeof(ResourceScope).GetProperty("RestrictScopeAccess", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(scope, true);
        }

        [Test]
        public void GlobalLifecycleAliasesAndExternalResourcesAreDenied()
        {
            using var root = new ResourceScope("game");
            using var runtime = new LuaRuntime(GameManifest.Parse(GameManifestTests.ValidJson), new RecordingGameLog(), _ => { }, root, new FakeAssetProvider());
            runtime.Execute(@"outside=Entity.create({name='outside'})
                subscription=Events.on('test',function() end)
                cached=Scenes.load
                assert(Diagnostics.getApiContracts('Scenes').load.permission=='globalLifecycle')
                assert(Diagnostics.getApiContracts('Save').write.allowedDuringShutdown)", "setup");
            using var isolated = root.CreateChild("invocation");
            Restrict(isolated);
            var function = runtime.Execute(@"return function()
                local function denied(fn,...)
                    local ok,err=pcall(fn,...)
                    assert(not ok and tostring(err):find('Global lifecycle permission required',1,true),tostring(err))
                end
                denied(cached,'missing')
                denied(GameStates.register,'missing',{})
                denied(Network.configure)
                denied(Network.startHost)
                denied(Network.Auth.signOut)
                denied(Network.Rooms.find)
                denied(Application.quit)
                denied(Audio.setMasterVolume,0.5)
                denied(Localization.setLocale,'en')
                denied(Save.write,'blocked',{})
                assert(not pcall(Entity.destroy,outside))
                assert(not pcall(Events.off,subscription))
                local entity=Entity.create({name='own'})
                assert(entity:isAlive())
                entity:destroy()
                return true
            end", "restricted");
            var completion = runtime.Scheduler.Start(function, isolated, true);
            Assert.That(completion.Error, Is.Null);
            Assert.That(completion.Result.Boolean, Is.True);
        }

        [Test]
        public void DirectNativeAllocationCannotEscapeRestrictedInvocation()
        {
            var script = new Script();
            using var root = new ResourceScope("game");
            using var isolated = root.CreateChild("invocation");
            using var scheduler = new LuaScheduler(script, 10000);
            Restrict(isolated);
            script.Globals.Set("probe", DynValue.NewCallback((context, args) =>
            {
                Assert.Throws<ScriptRuntimeException>(() => scheduler.CreateOperation(root, _ => { }));
                Assert.Throws<ScriptRuntimeException>(() => root.CreateChild("escape"));
                var operation = scheduler.CreateOperation(isolated, op => op.Complete(DynValue.True));
                operation.Dispose();
                return DynValue.True;
            }));
            var completion = scheduler.Start(script.DoString("return function() return probe() end"), isolated, true);
            Assert.That(completion.Error, Is.Null);
            Assert.That(completion.Result.Boolean, Is.True);
        }

        [Test]
        public void CancellingTaskCancelsItsPendingLoadButNotIndependentWork()
        {
            var provider = new FakeAssetProvider { AutoComplete = false };
            provider.Content["text/owned"] = "owned";
            provider.Content["text/shared"] = "shared";
            using var root = new ResourceScope("game");
            using var runtime = new LuaRuntime(GameManifest.Parse(GameManifestTests.ValidJson), new RecordingGameLog(), _ => { }, root, provider);
            var shared = runtime.Assets.Load("text/shared", "text", root);
            var function = runtime.Execute("return function() await(Assets.load('text/owned','text')) end", "task");
            var task = runtime.Scheduler.Start(function, root, true);
            runtime.Scheduler.TickUpdate(0.1, 0.1);
            Assert.That(provider.Requests.Count, Is.EqualTo(2));
            task.Dispose();
            Assert.That(task.Error, Is.Not.Null);
            Assert.That(provider.Requests.Find(request => request.Key == "text/owned").Released, Is.True);
            Assert.That(shared.IsDone, Is.False);
            Assert.That(provider.Releases, Is.EqualTo(1));
            shared.Dispose();
            Assert.That(provider.Releases, Is.EqualTo(2));
        }

        [Test]
        public void RevokedWaiterCancelsWithoutCancellingExternalWait()
        {
            var script = new Script();
            using var root = new ResourceScope("game");
            using var isolated = root.CreateChild("invocation");
            using var scheduler = new LuaScheduler(script, 10000);
            var active = true;
            typeof(ResourceScope).GetProperty("ScriptExecutionGuard", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(isolated, (Func<bool>)(() => active));
            var shared = scheduler.Wait(root, 100, true);
            script.Globals.Set("shared", scheduler.Token(shared));
            var waiter = scheduler.Start(script.DoString("return function() coroutine.yield(shared); return true end"), isolated, true);
            Assert.That(waiter.IsDone, Is.False);
            active = false;
            scheduler.TickUpdate(0.1, 0.1);
            Assert.That(waiter.IsDone, Is.True);
            Assert.That(waiter.Error, Is.Not.Null);
            Assert.That(shared.IsDone, Is.False);
        }

        [Test]
        public void ShutdownCancelsWorkAndClosesNewWorkAdmission()
        {
            var provider = new FakeAssetProvider { AutoComplete = false };
            provider.Content["text/pending"] = "pending";
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, provider);
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                Task.start(function() await(Assets.load('text/pending','text')) end)
            end,shutdown=function()
                assert(not pcall(Task.start,function() end))
                assert(not pcall(Resources.createScope,'late'))
                local ok,err=pcall(Scenes.load,'late')
                assert(not ok and tostring(err):find('Game is shutting down',1,true))
            end}", "Test", true);
            game.Tick(0.1, 0.1);
            game.Tick(0.1, 0.1);
            Assert.That(provider.Requests.Count, Is.EqualTo(1));
            game.Stop("test");
            Assert.That(game.State, Is.EqualTo(GameState.Stopped));
            Assert.That(log.Errors, Is.Empty);
            Assert.That(provider.Releases, Is.EqualTo(1));
        }

        [Test]
        public void PreviousManifestRemainsSupported()
        {
            Assert.DoesNotThrow(() => GameManifest.Parse(GameManifestTests.ValidJson.Replace("0.1.0", "0.19.10")));
        }
    }
}
