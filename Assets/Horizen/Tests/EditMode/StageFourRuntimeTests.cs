using Horizen.Configuration;
using Horizen.Core;
using MoonSharp.Interpreter;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Exercises state and mode transitions through the game VM without loading scenes.</summary>
    public sealed class StageFourRuntimeTests
    {
        private GameApplication game;
        private RecordingGameLog log;

        [SetUp]
        public void SetUp()
        {
            log = new RecordingGameLog();
            game = new GameApplication(log, new FakeAssetProvider());
        }

        [TearDown]
        public void TearDown() => game.Dispose();

        [Test]
        public void States_TransitionAndReleaseOwnedResources()
        {
            Start(@"return { main = function()
                local first
                GameStates.register('menu', {
                    initialize = function(self, config) self.value = config.value end,
                    enter = function(self) Log.info('enter:' .. self.value) end,
                    exit = function(self) Log.info('exit') end,
                    dispose = function(self) Log.info('dispose') end
                })
                GameStates.register('game', {enter = function(self) Log.info('game') end})
                first = await(GameStates.set('menu', {value = 42}))
                assert(first.value == 42 and GameStates.getCurrent() == 'menu')
                assert(not pcall(Resources.close, first.scope))
                local child = Resources.createScope('child', first.scope)
                local task = Task.start(function() await(Time.wait(100)) end, child)
                await(GameStates.set('game'))
                assert(Resources.isClosed(first.scope) and Resources.isClosed(child))
                assert(Task.status(task) == 'failed')
                assert(GameStates.getCurrent() == 'game')
                await(GameStates.clear())
                assert(GameStates.getCurrent() == nil)
            end}");
            Pump();
            Assert.That(log.Entries, Is.EqualTo(new[] { "enter:42", "exit", "dispose", "game" }));
        }

        [Test]
        public void Modes_PauseResumeDispatchAndFinish()
        {
            Start(@"local first
                return {main = function()
                    GameStates.register('playing', {})
                    await(GameStates.set('playing'))
                    GameModes.register('match', {
                        initialize = function(self) self.score = 0 end,
                        onEvent = function(self, name, value) assert(name == 'score'); self.score = self.score + value end,
                        pause = function(self) Log.info('pause') end,
                        resume = function(self) Log.info('resume') end,
                        finish = function(self, result) assert(result == 'win'); Log.info('finish') end,
                        update = function(self) self.score = self.score + 1 end,
                        dispose = function(self) Log.info('dispose') end })
                    first = await(GameModes.start('match'))
                    await(GameModes.dispatch('score', 7))
                    await(GameModes.pause())
                    assert(GameModes.isPaused() and first.score == 7)
                    Task.start(function()
                        await(Time.nextFrame())
                        assert(first.score == 7)
                        await(GameModes.resume())
                        await(Time.nextFrame())
                        assert(first.score > 7)
                        await(GameModes.finish('win'))
                        assert(GameModes.getCurrent() == nil and GameStates.getCurrent() == 'playing')
                        assert(Resources.isClosed(first.scope))
                        Log.info('done')
                    end)
                end}");
            Pump();
            for (var i = 0; i < 12; i++) Frame();
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Is.EqualTo(new[] { "pause", "resume", "finish", "dispose", "done" }));
        }

        [Test]
        public void TransitionFailure_ClearsFailedInstanceAndAllowsRecovery()
        {
            Start(@"return {main = function()
                assert(not pcall(GameStates.register, 'invalid', {enter = true}))
                GameStates.register('bad', {enter = function(self) error('failed enter') end,
                    dispose = function(self) Log.info('released') end})
                GameStates.register('good', {})
                local operation = GameStates.set('bad')
                assert(not pcall(GameStates.set, 'good'))
                assert(not pcall(function() await(operation) end))
                assert(GameStates.getCurrent() == nil)
                local next = await(GameStates.set('good'))
                assert(next.name == 'good')
                assert(not pcall(GameStates.unregister, 'good'))
                assert(GameStates.unregister('bad'))
            end}");
            Pump();
            Assert.That(log.Entries, Is.EqualTo(new[] { "released" }));
        }

        [Test]
        public void PendingStateTransition_CanBeCancelledWithoutEntering()
        {
            Start(@"return {main = function()
                GameStates.register('never', {enter = function() error('unexpected enter') end})
                local task = GameStates.set('never')
                assert(Task.cancel(task))
                assert(not pcall(function() await(task) end))
                assert(GameStates.getCurrent() == nil)
                GameStates.register('next', {})
                await(GameStates.set('next'))
            end}");
            Pump();
        }

        [Test]
        public void SceneHandles_RejectForgeryAndCancelledLoad()
        {
            Start(@"return {main = function()
                assert(not pcall(Scenes.isLoaded, {address='fake'}))
                assert(#Scenes.getAll() == 0)
                local task = Scenes.load('not-loaded')
                assert(not pcall(Scenes.load, 'not-loaded'))
                assert(Task.cancel(task))
                assert(not pcall(function() await(task) end))
                assert(Scenes.find('not-loaded') == nil)
                local next = Scenes.load('not-loaded')
                assert(Task.cancel(next))
            end}");
            Pump();
        }

        private void Start(string source)
        {
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), source, "Test", true);
        }

        private void Frame()
        {
            game.Tick(0.1, 0.1);
            game.Dispatch("update", DynValue.NewNumber(0.1));
        }

        private void Pump()
        {
            for (var i = 0; i < 30 && game.State == GameState.Starting; i++) Frame();
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
