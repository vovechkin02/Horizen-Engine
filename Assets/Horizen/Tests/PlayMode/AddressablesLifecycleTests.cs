using System.Collections;
using Horizen.Assets;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Qualifies real Addressables instance ownership using the registered sample prefab.</summary>
    public sealed class AddressablesLifecycleTests
    {
        [UnityTest]
        public IEnumerator InstanceLease_ReleasesNativeGameObject()
        {
            var provider = new AddressablesAssetProvider();
            var request = provider.Instantiate("prefabs/horizen-sample");
            GameObject instance = null;
            try
            {
                var deadline = Time.realtimeSinceStartupAsDouble + 20;
                while (!request.IsDone)
                {
                    Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline));
                    yield return null;
                }
                Assert.That(request.Error, Is.Null, "Run Horizen > Setup Sample Game first.");
                instance = request.Result as GameObject;
                Assert.That(instance != null, Is.True);
            }
            finally { request.Dispose(); }
            request.Dispose();
            yield return null;
            Assert.That(instance == null, Is.True, "The Addressable instance should have been destroyed.");
        }
    }
}
