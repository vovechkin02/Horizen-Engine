using System;
using Horizen.Configuration;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Validates the bootstrap manifest contract.</summary>
    public sealed class GameManifestTests
    {
        internal const string ValidJson = @"{
            ""schemaVersion"": 1, ""id"": ""test.game"", ""name"": ""Test Game"",
            ""version"": ""1.0.0"", ""engineVersion"": ""0.1.0"",
            ""scripts"": { ""entryPoint"": ""scripts/main"", ""entryFunction"": ""main"" },
            ""settings"": { ""targetFrameRate"": 60, ""fixedTimeStep"": 0.02,
                ""runInBackground"": true, ""instructionBudget"": 10000, ""startupTimeoutSeconds"": 10 }
        }";

        [Test]
        public void Parse_ValidManifest_ResolvesEntryPoint()
        {
            var manifest = GameManifest.Parse(ValidJson);
            Assert.That(manifest.scripts.entryPoint, Is.EqualTo("scripts/main"));
            Assert.That(manifest.scripts.entryFunction, Is.EqualTo("main"));
            Assert.That(manifest.settings.fixedTimeStep, Is.EqualTo(0.02f));
        }

        [Test]
        public void Parse_StageOneManifest_DefaultsModuleAndAssetSettings()
        {
            var manifest = GameManifest.Parse(ValidJson);
            Assert.That(manifest.scripts.modulePrefix, Is.EqualTo("scripts/"));
            Assert.That(manifest.assets.preloadLabels, Is.Empty);
            Assert.That(GameManifest.EngineVersion, Is.EqualTo("0.19.30"));
        }

        [TestCase("\"schemaVersion\": 1", "\"schemaVersion\": 2")]
        [TestCase("\"engineVersion\": \"0.1.0\"", "\"engineVersion\": \"9.0.0\"")]
        [TestCase("\"scripts/main\"", "\"\"")]
        [TestCase("\"entryFunction\": \"main\"", "\"entryFunction\": \"invalid.name\"")]
        [TestCase("\"instructionBudget\": 10000", "\"instructionBudget\": 0")]
        [TestCase("\"fixedTimeStep\": 0.02", "\"fixedTimeStep\": 0")]
        [TestCase("\"startupTimeoutSeconds\": 10", "\"startupTimeoutSeconds\": 0")]
        public void Parse_InvalidManifest_RejectsConfiguration(string oldValue, string newValue)
        {
            Assert.Throws<ArgumentException>(() => GameManifest.Parse(ValidJson.Replace(oldValue, newValue)));
        }
    }
}
