using System;
using Horizen.Characters;
using Horizen.Configuration;
using Horizen.Core;
using MoonSharp.Interpreter;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Horizen.Tests
{
    /// <summary>Exercises definition validation and transaction failure paths with the deterministic asset provider.</summary>
    public sealed class StageFiveRuntimeTests
    {
        private GameApplication game;
        private FakeAssetProvider provider;
        private RecordingGameLog log;

        [SetUp]
        public void SetUp()
        {
            provider = new FakeAssetProvider();
            log = new RecordingGameLog();
            game = new GameApplication(log, provider);
        }
        [TearDown]
        public void TearDown() => game.Dispose();

        [Test]
        public void Definition_RejectsIncompleteInputInventoryAndNavigation()
        {
            Assert.Throws<ArgumentException>(() => new CharacterDefinition { controller = "player" }.Validate());
            Assert.Throws<ArgumentException>(() => new CharacterDefinition { inventory = true }.Validate());
            Assert.Throws<ArgumentException>(() => new CharacterDefinition { perspective = "both", startingPerspective = "invalid" }.Validate());
            Assert.Throws<ArgumentException>(() => new CharacterDefinition { model = "a", models = new[] { new CharacterModelDefinition { model = "b" } } }.Validate());
        }

        [Test]
        public void Template_CopiesDefinitionAndNestedArrays()
        {
            var template = ScriptableObject.CreateInstance<CharacterTemplate>();
            try
            {
                template.definition.models = new[] { new CharacterModelDefinition { model = "original" } };
                var copy = template.CopyDefinition();
                copy.models[0].model = "changed";
                Assert.That(template.definition.models[0].model, Is.EqualTo("original"));
            }
            finally { Object.DestroyImmediate(template); }
        }

        [Test]
        public void MissingModel_RejectsAndReleasesIdForRetry()
        {
            Start(@"return {main=function()
                for i=1,2 do
                    local ok = pcall(function() await(Character.create({id='retry', model='missing'})) end)
                    assert(not ok and not Character.exists('retry'))
                end
                assert(#Character.getAll() == 0)
            end}");
            Pump();
            Assert.That(provider.Requests.Count, Is.EqualTo(2));
            Assert.That(provider.Releases, Is.EqualTo(2));
        }

        [Test]
        public void Cancellation_ReleasesRequestAndReservation()
        {
            provider.AutoComplete = false;
            Start(@"return {main=function()
                local task = Character.create({id='cancel', model='slow'})
                await(Time.nextFrame()); await(Time.nextFrame())
                assert(Task.cancel(task))
                assert(not pcall(function() await(task) end))
                assert(not Character.exists('cancel'))
                local retry = Character.create({id='cancel', model='slow'})
                assert(Task.cancel(retry))
            end}");
            Pump();
            Assert.That(provider.Requests.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(provider.Releases, Is.EqualTo(provider.Requests.Count));
        }

        [Test]
        public void InvalidPrefabAndEntity_CannotRegisterAsCharacters()
        {
            var prefab = new GameObject("not-a-character");
            try
            {
                provider.Content.Add("bad", prefab);
                Start(@"return {main=function()
                    assert(not pcall(function() await(Character.spawn('bad')) end))
                    local entity = Entity.create()
                    assert(not pcall(Character.attach, entity))
                    assert(#Character.getAll() == 0)
                end}");
                Pump();
                Assert.That(provider.Releases, Is.EqualTo(1));
            }
            finally { Object.DestroyImmediate(prefab); }
        }
        private void Start(string source)
        {
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), source, "Test", true);
        }
        private void Pump()
        {
            for (var i = 0; i < 40 && game.State == GameState.Starting; i++)
            {
                game.Tick(0.1, 0.1);
                game.Dispatch("update", DynValue.NewNumber(0.1));
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
