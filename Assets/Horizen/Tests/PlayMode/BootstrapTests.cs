using System.Collections;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Checks real startup and host persistence after sample Addressables setup.</summary>
    public sealed class BootstrapTests
    {
        [UnityTest]
        public IEnumerator Bootstrap_StartsOneHostAndSurvivesSceneTransition()
        {
            var deadline = Time.realtimeSinceStartup + 65f;
            while (EngineBootstrapper.Current == null || EngineBootstrapper.Current.State == GameState.Starting)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Startup timed out.");
                yield return null;
            }

            var host = EngineBootstrapper.Current;
            Assert.That(host.State, Is.EqualTo(GameState.Running), "Run Horizen > Setup Sample Game first.");
            Assert.That(Object.FindObjectsByType<EngineRuntime>().Length, Is.EqualTo(1));
            var original = SceneManager.GetActiveScene();
            var additional = SceneManager.CreateScene("HorizenBootstrapTest");
            Assert.That(SceneManager.SetActiveScene(additional), Is.True);
            yield return null;
            Assert.That(EngineBootstrapper.Current, Is.SameAs(host));
            SceneManager.SetActiveScene(original);
            yield return SceneManager.UnloadSceneAsync(additional);
            Assert.That(host.State, Is.EqualTo(GameState.Running));
        }
    }
}
