using System;
using Horizen.Assets;
using Horizen.Configuration;
using Horizen.Lifetimes;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Checks startup label expansion and transfer of persistent asset ownership.</summary>
    public sealed class StartupContentTests
    {
        [Test]
        public void Load_CopiesModulesAndRetainsOnlyPreloadAssets()
        {
            var manifest = GameManifest.Parse(GameManifestTests.ValidJson);
            manifest.scripts.moduleLabel = "scripts";
            manifest.assets.preloadLabels = new[] { "startup" };
            var provider = new FakeAssetProvider();
            provider.Content["scripts/main"] = "return {}";
            provider.Content["scripts/helper"] = "return 1";
            provider.Labels["scripts"] = new[] { new AssetLocation("scripts/helper", "scripts/helper"), new AssetLocation("scripts/main", "scripts/main") };
            using var scope = new ResourceScope("game");
            using var loader = new StartupContentLoader(manifest, provider, scope);
            for (var i = 0; i < 10 && !loader.IsDone; i++) loader.Poll();
            Assert.That(loader.IsDone, Is.True);
            Assert.That(loader.EntrySource, Is.EqualTo("return {}"));
            Assert.That(loader.Sources["scripts/helper"], Is.EqualTo("return 1"));
            Assert.That(provider.Requests.Count, Is.EqualTo(4));
            Assert.That(provider.Releases, Is.EqualTo(3));
            scope.Dispose();
            Assert.That(provider.Releases, Is.EqualTo(4));
        }

        [Test]
        public void Load_FailureDisposesTheCurrentRequest()
        {
            var manifest = GameManifest.Parse(GameManifestTests.ValidJson);
            var provider = new FakeAssetProvider();
            using var scope = new ResourceScope("game");
            using var loader = new StartupContentLoader(manifest, provider, scope);
            Assert.Throws<InvalidOperationException>(() => loader.Poll());
            loader.Dispose();
            Assert.That(provider.Releases, Is.EqualTo(1));
        }
    }
}
