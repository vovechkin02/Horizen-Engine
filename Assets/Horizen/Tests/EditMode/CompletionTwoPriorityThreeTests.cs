using Horizen.Configuration;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Retains manifest compatibility with the previous character recipe release.</summary>
    public sealed class CompletionTwoPriorityThreeTests
    {
        [Test]
        public void PreviousRecipeManifestRemainsAccepted()
        {
            Assert.DoesNotThrow(() => GameManifest.Parse(GameManifestTests.ValidJson.Replace("0.1.0", "0.19.12")));
        }
    }
}
