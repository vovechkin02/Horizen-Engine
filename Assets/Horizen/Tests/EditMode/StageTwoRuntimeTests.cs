using System.Collections.Generic;
using Horizen.Assets;
using Horizen.Configuration;
using Horizen.Core;
using MoonSharp.Interpreter;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Integration tests run against the real MoonSharp interpreter and a deterministic asset backend.</summary>
    public sealed class StageTwoRuntimeTests
    {
        private FakeAssetProvider provider;
        private RecordingGameLog log;
        private GameApplication game;
        private GameManifest manifest;

        [SetUp]
        public void SetUp()
        {
            provider = new FakeAssetProvider();
            log = new RecordingGameLog();
            game = new GameApplication(log, provider);
            manifest = GameManifest.Parse(GameManifestTests.ValidJson);
        }

        [TearDown]
        public void TearDown() => game.Dispose();

        [Test]
        public void AsyncMain_GatesUpdatesAndResumesAtNextFrame()
        {
            Start(@"return { main = function() Log.info('before'); await(Time.nextFrame()); Log.info('after') end,
                update = function() Log.info('update') end }");
            Assert.That(game.State, Is.EqualTo(GameState.Starting));
            game.Dispatch("update", DynValue.NewNumber(1));
            game.TickFixed();
            Assert.That(log.Entries, Is.EqualTo(new[] { "before" }));
            game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running));
            game.Dispatch("update", DynValue.NewNumber(1));
            Assert.That(log.Entries, Is.EqualTo(new[] { "before", "after", "update" }));
        }

        [Test]
        public void Timers_RespectScaledRealAndFixedTime()
        {
            Start(@"return {main = function()
                await(Time.waitRealtime(1)); Log.info('real')
                await(Time.wait(1)); Log.info('scaled')
                await(Time.nextFixedUpdate()); Log.info('fixed')
            end}");
            game.Tick(0, 1);
            Assert.That(log.Entries, Is.EqualTo(new[] { "real" }));
            game.Tick(0, 2);
            Assert.That(log.Entries.Count, Is.EqualTo(1));
            game.Tick(1, 1);
            Assert.That(log.Entries, Is.EqualTo(new[] { "real", "scaled" }));
            game.TickFixed();
            Assert.That(game.State, Is.EqualTo(GameState.Running));
            Assert.That(log.Entries, Is.EqualTo(new[] { "real", "scaled", "fixed" }));
        }

        [Test]
        public void Modules_CacheIdentityAndLoadOptionalModuleAsTask()
        {
            provider.Content["scripts/optional"] = "Log.info('optional loaded'); return { value = 42 }";
            Start(@"local shared = require('core.shared')
                assert(shared == require('core.shared'))
                return { main = function()
                    local a = await(Modules.load('optional'))
                    local b = await(Modules.load('optional'))
                    assert(a == b and a.value == 42 and shared.value == 9)
                    assert(require('optional') == a)
                end }", new Dictionary<string, string> { ["scripts/core/shared"] = "Log.info('shared loaded'); return { value = 9 }" });
            Pump();
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Is.EqualTo(new[] { "shared loaded", "optional loaded" }));
            Assert.That(provider.Requests.Count, Is.EqualTo(1));
            Assert.That(provider.Releases, Is.EqualTo(1));
        }

        [Test]
        public void Modules_RejectCyclesAndTraversalWithoutPoisoningOtherModules()
        {
            Start(@"return {main = function()
                for i = 1, 2 do
                    local ok, message = pcall(require, 'cycle')
                    assert(not ok and string.find(message, 'Cyclic require'))
                end
                local ok = pcall(require, '../other'); assert(not ok)
                assert(require('valid') == 7)
            end}", new Dictionary<string, string>
            {
                ["scripts/cycle"] = "return require('cycle')",
                ["scripts/valid"] = "return 7"
            });
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }

        [Test]
        public void Assets_ReleaseExactlyOnceAndInheritTaskScope()
        {
            provider.Content["data/text"] = "hello";
            Start(@"return {main = function()
                local scope = Resources.createScope('level')
                local t = Task.start(function()
                    local asset = await(Assets.load('data/text', 'text'))
                    assert(Assets.getText(asset) == 'hello')
                    return asset
                end, scope)
                local handle = await(t)
                assert(not Assets.isReleased(handle))
                Resources.close(scope)
                assert(Assets.isReleased(handle))
                Assets.release(handle)
                assert(not pcall(Assets.getText, handle))
            end}");
            Pump();
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(provider.Releases, Is.EqualTo(1));
            game.Stop("test");
            Assert.That(provider.Releases, Is.EqualTo(1));
        }

        [Test]
        public void Assets_CancellationAndFailureReleasePendingHandles()
        {
            provider.AutoComplete = false;
            provider.Content["data/text"] = "hello";
            Start(@"return {main = function()
                local scope = Resources.createScope('temporary')
                local op = Assets.load('data/text', 'text', scope)
                await(Time.nextFrame())
                Resources.close(scope)
                assert(Task.status(op) == 'failed')
                local ok, message = pcall(function() await(op) end)
                assert(not ok and string.find(message, 'cancelled'))
                local missing = Assets.load('missing', 'text')
                local ok2 = pcall(function() await(missing) end)
                assert(not ok2)
            end}");
            game.Tick(0.1, 0.1);
            Assert.That(provider.Releases, Is.EqualTo(1));
            game.Tick(0.1, 0.1);
            game.Tick(0.1, 0.1);
            Assert.That(provider.Requests.Count, Is.EqualTo(2));
            provider.Requests[1].IsDone = true;
            Pump();
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(provider.Releases, Is.EqualTo(2));
        }

        [Test]
        public void AssetTimeout_ReleasesPendingRequestAndAllowsRecovery()
        {
            provider.AutoComplete = false;
            provider.Content["slow"] = "slow";
            Start(@"return {main = function()
                local ok, message = pcall(function() await(Assets.load('slow', 'text')) end)
                assert(not ok and string.find(message, 'timed out'))
            end}");
            game.Tick(0, 1);
            game.Tick(0, 10);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(provider.Releases, Is.EqualTo(1));
        }

        [Test]
        public void Tasks_CombineAndCancel()
        {
            Start(@"return {main = function()
                local first = Task.start(function() await(Time.nextFrame()); return 4 end)
                local second = Task.start(function() await(Time.wait(2)); return 5 end)
                local winner = await(Task.any({first, second}))
                assert(winner.index == 1 and winner.value == 4)
                local both = await(Task.all({first, second}))
                assert(both.count == 2 and both[1] == 4 and both[2] == 5)
                local task = Task.start(function() Log.info('unexpected') end)
                assert(Task.cancel(task) and not Task.cancel(task))
                assert(not pcall(function() await(task) end))
                Log.info('done')
            end}");
            Pump(20, 0.25);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Is.EqualTo(new[] { "done" }));
        }

        [Test]
        public void Shutdown_CancelsOutstandingOperationsAndReleasesAssets()
        {
            provider.Content["ready"] = "ready";
            provider.Content["pending"] = "pending";
            Start(@"return {main = function()
                await(Assets.load('ready', 'text'))
                await(Assets.load('pending', 'text'))
                Log.info('unexpected')
            end, shutdown = function() Log.info('shutdown') end}");
            game.Tick(0.1, 0.1);
            provider.AutoComplete = false;
            game.Tick(0.1, 0.1);
            Assert.That(provider.Requests.Count, Is.EqualTo(2));
            game.Stop("test");
            Assert.That(provider.Releases, Is.EqualTo(2));
            Assert.That(log.Entries, Is.EqualTo(new[] { "shutdown" }));
        }

        [Test]
        public void AssetQueries_ReturnValuesAndReleaseNativeRequests()
        {
            provider.Content["asset"] = "asset";
            Start(@"return {main = function()
                assert(await(Assets.exists('asset')))
                assert(not await(Assets.exists('missing')))
                assert(await(Assets.getLocations('asset'))[1] == 'asset')
                assert(await(Assets.getDownloadSize('asset')) == 1024)
                assert(await(Assets.downloadDependencies('asset')))
            end}");
            Pump();
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(provider.Releases, Is.EqualTo(5));
        }

        [Test]
        public void FrameCallbacks_CannotYield()
        {
            Start("return { main = function() end, update = function() await(Time.nextFrame()) end }");
            game.Dispatch("update", DynValue.NewNumber(0.1));
            Assert.That(game.State, Is.EqualTo(GameState.Faulted));
            Assert.That(log.Errors[0], Does.Contain("cannot yield"));
        }

        [Test]
        public void BackgroundTask_InstructionBudgetFailsGame()
        {
            Start("return { main = function() Task.start(function() while true do end end) end }");
            game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Faulted));
            Assert.That(log.Errors[0], Does.Contain("instruction budget"));
        }

        private void Start(string source, IReadOnlyDictionary<string, string> modules = null)
        {
            game.BeginStartup();
            game.Start(manifest, source, "Test", true, modules);
        }

        private void Pump(int frames = 20, double delta = 0.1)
        {
            for (var i = 0; i < frames && game.State == GameState.Starting; i++) game.Tick(delta, delta);
        }
    }
}
