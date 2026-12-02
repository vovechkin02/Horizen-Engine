using System;
using System.Reflection;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Horizen.Tests
{
    /// <summary>Tests bounded visual descriptors, ambiguous mounts and inert visual asset validation.</summary>
    public sealed class CompletionThreePriorityFourTests
    {
        private static Type RuntimeType(string name) => typeof(GameApplication).Assembly.GetType("Horizen.Networking.Characters." + name, true);
        private static MethodInfo Method(string type, string name) => RuntimeType(type).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);
        private const string Vector = "{\"x\":0,\"y\":0,\"z\":0}";
        private const string Scale = "{\"x\":1,\"y\":1,\"z\":1}";
        private const string Rotation = "{\"x\":0,\"y\":0,\"z\":0,\"w\":1}";
        private static string Part(string address, int slot, string mount = ".") => "{\"address\":\"" + address + "\",\"controller\":\"\",\"mount\":\"" + mount + "\",\"slot\":" + slot + ",\"rootMount\":false,\"position\":" + Vector + ",\"scale\":" + Scale + ",\"rotation\":" + Rotation + "}";
        private static string Frame(string equipment = "") => "{\"schema\":1,\"body\":" + Part("body", -1) + ",\"equipment\":[" + equipment + "],\"scale\":" + Scale + "}";
        private static string Gear(int slot, string mount = "Hand") => "{\"visual\":" + Part("item", slot, mount) + ",\"attachments\":[]}";

        [Test]
        public void VisualDescriptorRejectsDuplicateSlotsInvalidPathsAndOverflow()
        {
            var parse = Method("RecipeVisualFrame", "Parse");
            Assert.That(parse.Invoke(null, new object[] { Frame(Gear(0) + "," + Gear(1)) }), Is.Not.Null);
            Assert.Throws<TargetInvocationException>(() => parse.Invoke(null, new object[] { Frame(Gear(0) + "," + Gear(0)) }));
            Assert.Throws<TargetInvocationException>(() => parse.Invoke(null, new object[] { Frame(Gear(0, "../Root")) }));
            Assert.Throws<TargetInvocationException>(() => parse.Invoke(null, new object[] { Frame().Replace("\"body\"", "\"" + new string('x', 5000) + "\"") }));
            Assert.Throws<TargetInvocationException>(() => parse.Invoke(null, new object[] { Frame().Replace(Rotation, Vector) }));
        }

        [Test]
        public void NativeMountResolutionRejectsDuplicateNames()
        {
            var root = new GameObject("Root");
            try
            {
                var hand = new GameObject("Hand"); hand.transform.SetParent(root.transform, false);
                var relative = Method("RecipeVisualFrame", "RelativePath");
                var find = Method("RecipeVisualFrame", "FindMount");
                Assert.That(relative.Invoke(null, new object[] { root.transform, hand.transform }), Is.EqualTo("Hand"));
                Assert.That(find.Invoke(null, new object[] { root.transform, "Hand" }), Is.SameAs(hand.transform));
                new GameObject("Hand").transform.SetParent(root.transform, false);
                Assert.Throws<TargetInvocationException>(() => relative.Invoke(null, new object[] { root.transform, hand.transform }));
                Assert.Throws<TargetInvocationException>(() => find.Invoke(null, new object[] { root.transform, "Hand" }));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void InertPrefabValidationRejectsNativePhysicsBeforeInstantiation()
        {
            var path = "Assets/HorizenVisualTest-" + Guid.NewGuid().ToString("N") + ".prefab";
            var root = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var validate = Method("RecipeVisualInstance", "ValidatePrefab");
                var asset = PrefabUtility.SaveAsPrefabAsset(root, path);
                Assert.Throws<TargetInvocationException>(() => validate.Invoke(null, new object[] { asset }));
                Object.DestroyImmediate(root.GetComponent<Collider>());
                asset = PrefabUtility.SaveAsPrefabAsset(root, path);
                Assert.DoesNotThrow(() => validate.Invoke(null, new object[] { asset }));
                root.AddComponent<Rigidbody>();
                asset = PrefabUtility.SaveAsPrefabAsset(root, path);
                Assert.Throws<TargetInvocationException>(() => validate.Invoke(null, new object[] { asset }));
            }
            finally { Object.DestroyImmediate(root); AssetDatabase.DeleteAsset(path); }
        }

        [Test]
        public void BlueprintModelSelectionAndPreviousManifestRemainValidated()
        {
            Assert.DoesNotThrow(() => GameManifest.Parse(GameManifestTests.ValidJson.Replace("0.1.0", "0.19.23")));
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local blueprint={schema=1,carrier='recipe',character=Character.makeRecipe({controller='ai',models={{model='one'},{model='two'}}}),modelIndex=2}
                assert(Network.Recipes.validate(blueprint))
                blueprint.modelIndex=3;assert(not pcall(Network.Recipes.validate,blueprint))
                blueprint.modelIndex=0;assert(not pcall(Network.Recipes.validate,blueprint))
                blueprint.modelIndex=nil;assert(Network.Recipes.validate(blueprint))
                blueprint.character=Character.makeRecipe({controller='ai'});blueprint.modelIndex=1
                assert(not pcall(Network.Recipes.validate,blueprint))
            end}", "Test", true);
            for (var i = 0; i < 30 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
