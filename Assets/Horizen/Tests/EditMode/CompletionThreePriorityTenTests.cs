using System;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Tests manifest compatibility and immutable signed-only admission policy.</summary>
    public sealed class CompletionThreePriorityTenTests
    {
        private static string Manifest(string deployment) => GameManifestTests.ValidJson.Replace("\"settings\":", "\"deployment\":" + deployment + ",\"settings\":");

        [Test]
        public void SignedAdmissionRequiresRecipeDirectAndDefaultsToLegacyBehavior()
        {
            Assert.That(GameManifest.Parse(GameManifestTests.ValidJson).deployment.requireSignedAdmission, Is.False);
            Assert.Throws<ArgumentException>(() => GameManifest.Parse(Manifest("{\"networkPolicy\":\"development\",\"requireSignedAdmission\":true}")));
            Assert.That(GameManifest.Parse(Manifest("{\"networkPolicy\":\"recipeDirect\",\"requireSignedAdmission\":true}")).deployment.requireSignedAdmission, Is.True);
            Assert.DoesNotThrow(() => GameManifest.Parse(GameManifestTests.ValidJson.Replace("0.1.0", "0.19.29")));
            Assert.That(GameManifest.NetworkProtocolVersion, Is.EqualTo(25));
        }

        [Test]
        public void SignedOnlyPolicyRejectsLegacyConfigurationAndIssuance()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(Manifest("{\"networkPolicy\":\"recipeDirect\",\"requireSignedAdmission\":true}")), @"return {main=function(context)
                assert(context.requireSignedAdmission and Network.requiresSignedAdmission())
                assert(Network.getDeploymentPolicy()=='recipeDirect')
                assert(not pcall(Network.Admission.configure,{tickets={}}))
                assert(not pcall(Network.Admission.issue,'player',60))
                assert(not pcall(Network.Admission.configureCloud))
                assert(Network.Admission.disable())
                assert(Network.requiresSignedAdmission())
                assert(not pcall(Network.Admission.configure,{tickets={}}))
            end}", "Test", true);
            for (var i = 0; i < 30 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
