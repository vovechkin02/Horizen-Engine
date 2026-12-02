using System;
using Horizen.Configuration;
using Horizen.Core;
using MoonSharp.Interpreter;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Exercises the actual MoonSharp VM through the application lifecycle.</summary>
    public sealed class GameApplicationTests
    {
        private RecordingGameLog log;
        private GameApplication game;
        private GameManifest manifest;

        [SetUp]
        public void SetUp()
        {
            log = new RecordingGameLog();
            game = new GameApplication(log);
            manifest = GameManifest.Parse(GameManifestTests.ValidJson);
        }

        [TearDown]
        public void TearDown() => game.Dispose();

        [Test]
        public void Lifecycle_UsesPersistentStateAndStopsExactlyOnce()
        {
            Start(@"local n = 0
                return {
                    main = function(c) Log.info(c.gameId) end,
                    update = function(dt) n = n + dt end,
                    fixedUpdate = function(dt) n = n + dt end,
                    lateUpdate = function(dt) Log.info(tostring(n + dt)) end,
                    onPause = function() Log.info('pause') end,
                    onResume = function() Log.info('resume') end,
                    onFocusChanged = function(f) Log.info(tostring(f)) end,
                    onLowMemory = function() Log.info('memory') end,
                    shutdown = function(reason) Log.info(reason) end
                }");
            Assert.That(game.State, Is.EqualTo(GameState.Running));
            game.Dispatch("update", DynValue.NewNumber(1));
            game.Dispatch("fixedUpdate", DynValue.NewNumber(2));
            game.Dispatch("lateUpdate", DynValue.NewNumber(3));
            game.Dispatch("onPause");
            game.Dispatch("onResume");
            game.Dispatch("onFocusChanged", DynValue.NewBoolean(false));
            game.Dispatch("onLowMemory");
            game.Stop("requested");
            game.Stop("duplicate");
            game.Dispatch("update", DynValue.NewNumber(1));
            Assert.That(game.State, Is.EqualTo(GameState.Stopped));
            Assert.That(log.Entries, Is.EqualTo(new[] { "test.game", "6", "pause", "resume", "false", "memory", "requested" }));
            Assert.That(log.Errors, Is.Empty);
        }

        [Test]
        public void Startup_OnlyRunsOnce()
        {
            Start("return { main = function() Log.info('main') end }");
            Assert.Throws<InvalidOperationException>(() => game.BeginStartup());
            Assert.Throws<InvalidOperationException>(() => game.Start(manifest, "", "test", true));
            Assert.That(log.Entries, Is.EqualTo(new[] { "main" }));
        }

        [TestCase("return nil")]
        [TestCase("return {}")]
        [TestCase("return { main = function() end, update = 4 }")]
        [TestCase("return { broken = ")]
        public void Startup_InvalidEntry_Faults(string source)
        {
            Start(source);
            Assert.That(game.State, Is.EqualTo(GameState.Faulted));
            Assert.That(log.Errors.Count, Is.EqualTo(1));
        }

        [Test]
        public void MainFailure_ShutsDownPartialInitialization()
        {
            Start(@"return { main = function() error('failure') end,
                onError = function(message) Log.info('error') end,
                shutdown = function(reason) Log.info(reason) end }");
            Assert.That(game.State, Is.EqualTo(GameState.Faulted));
            Assert.That(log.Entries, Is.EqualTo(new[] { "error", "error" }));
            Assert.That(log.Errors[0], Does.Contain("failure"));
        }

        [Test]
        public void UpdateFailure_ReportsErrorAndPreventsFurtherCallbacks()
        {
            Start(@"return { main = function() end,
                update = function() error('update failure') end,
                onError = function(message) Log.info('reported') end,
                shutdown = function(reason) Log.info(reason) end }");
            game.Dispatch("update", DynValue.NewNumber(1));
            game.Dispatch("update", DynValue.NewNumber(1));
            Assert.That(game.State, Is.EqualTo(GameState.Faulted));
            Assert.That(log.Entries, Is.EqualTo(new[] { "reported", "error" }));
            Assert.That(log.Errors.Count, Is.EqualTo(1));
        }

        [Test]
        public void Quit_IsDeferredAndFirstRequestWins()
        {
            Start(@"return { main = function() Application.quit(7); Application.quit(8) end,
                update = function() Log.info('unexpected') end,
                shutdown = function(reason) Log.info(reason) end }");
            Assert.That(game.QuitRequested, Is.True);
            Assert.That(game.ExitCode, Is.EqualTo(7));
            game.Dispatch("update", DynValue.NewNumber(1));
            game.Stop("requested");
            Assert.That(log.Entries, Is.EqualTo(new[] { "requested" }));
        }

        [Test]
        public void StopDuringStartup_DoesNotExecuteMain()
        {
            game.BeginStartup();
            game.Stop("cancelled");
            Assert.That(game.State, Is.EqualTo(GameState.Stopped));
            Assert.Throws<InvalidOperationException>(() => game.Start(manifest, "", "test", true));
        }

        [Test]
        [Timeout(5000)]
        public void Startup_InfiniteLoop_ExceedsInstructionBudget()
        {
            Start("return { main = function() while true do end end }");
            Assert.That(game.State, Is.EqualTo(GameState.Faulted));
            Assert.That(log.Errors[0], Does.Contain("instruction budget"));
        }

        [Test]
        public void Sandbox_DoesNotExposeSystemLibraries()
        {
            Start(@"return { main = function()
                assert(io == nil and os == nil and debug == nil and dynamic == nil)
                assert(loadfile == nil and dofile == nil and type(require) == 'function' and coroutine == nil and __horizen_native == nil)
                Log.info('restricted')
            end }");
            Assert.That(game.State, Is.EqualTo(GameState.Running));
            Assert.That(log.Entries, Is.EqualTo(new[] { "restricted" }));
        }

        private void Start(string source)
        {
            game.BeginStartup();
            game.Start(manifest, source, "Test", true);
        }
    }
}
