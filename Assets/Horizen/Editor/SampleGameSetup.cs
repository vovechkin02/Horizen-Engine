using System;
using System.Linq;
using Horizen.Configuration;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Horizen.Editor
{
    /// <summary>Explicit, repeatable setup for the bundled sample; never runs on import.</summary>
    public static class SampleGameSetup
    {
        private const string ScriptDirectory = "Assets/Horizen/Samples/Scripts/";
        private const string PrefabPath = "Assets/Horizen/Samples/Prefabs/SampleInstance.prefab";
        private const string PrefabAddress = "prefabs/horizen-sample";
        private const string ModuleLabel = "horizen-sample-scripts";
        private const string ManifestPath = "Assets/Horizen/Resources/Horizen/game.json";
        private const string ScenePath = "Assets/Horizen/Samples/Bootstrap.unity";
        private static readonly string[] NetworkMapNames = { "Priority3MapA", "Priority3MapB" };
        private static readonly string[] LevelNames = { "Stage4LevelA", "Stage4LevelB" };
        private const string SampleAddress = "scripts/main";

        [MenuItem("Horizen/Setup Sample Game")]
        public static void Setup()
        {
            var manifestAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(ManifestPath);
            if (manifestAsset == null)
            {
                throw new InvalidOperationException("Missing Horizen sample manifest.");
            }

            var manifest = GameManifest.Parse(manifestAsset.text);
            if (manifest.id != "com.horizen.sample" || manifest.scripts.entryPoint != SampleAddress || manifest.scripts.moduleLabel != ModuleLabel ||
                manifest.scripts.modulePrefix != "scripts/")
            {
                throw new InvalidOperationException("The manifest has been customized. Register its entry and bootstrap scene manually.");
            }

            var settings = AddressableAssetSettingsDefaultObject.GetSettings(true);
            if (settings == null || settings.DefaultGroup == null)
            {
                throw new InvalidOperationException("Addressables settings or the default group could not be created.");
            }

            var names = new[] { "main", "shared", "optional", "sample_component", "network_stage12_qualification", "network_stage13_qualification", "network_stage17_qualification", "network_priority3_qualification", "network_priority10_qualification", "network_priority24_qualification", "network_priority25_qualification" };
            var guids = names.Select(name =>
            {
                var path = ScriptDirectory + name + ".lua";
                if (AssetDatabase.LoadAssetAtPath<TextAsset>(path) == null)
                    throw new InvalidOperationException($"Script has not imported: '{path}'.");
                var guid = AssetDatabase.AssetPathToGUID(path);
                var address = "scripts/" + name;
                if (settings.groups.Where(group => group != null).SelectMany(group => group.entries)
                    .Any(entry => entry.address == address && entry.guid != guid))
                    throw new InvalidOperationException($"Address '{address}' is already assigned to another asset.");
                return guid;
            }).ToArray();

            if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) == null)
                throw new InvalidOperationException("Sample prefab has not imported.");
            var prefabGuid = AssetDatabase.AssetPathToGUID(PrefabPath);
            if (settings.groups.Where(group => group != null).SelectMany(group => group.entries)
                .Any(entry => entry.address == PrefabAddress && entry.guid != prefabGuid))
                throw new InvalidOperationException($"Address '{PrefabAddress}' is already assigned to another asset.");

            EnsureScene(ScenePath);
            foreach (var name in LevelNames)
            {
                var path = "Assets/Horizen/Samples/" + name + ".unity";
                EnsureScene(path);
                var guid = AssetDatabase.AssetPathToGUID(path);
                var address = "scenes/" + name;
                if (settings.groups.Where(group => group != null).SelectMany(group => group.entries)
                    .Any(entry => entry.address == address && entry.guid != guid))
                    throw new InvalidOperationException($"Address '{address}' is already assigned to another asset.");
                var level = settings.FindAssetEntry(guid) ?? settings.CreateOrMoveEntry(guid, settings.DefaultGroup);
                level.SetAddress(address, true);
                EditorUtility.SetDirty(level.parentGroup);
            }
            settings.AddLabel(ModuleLabel);
            for (var i = 0; i < names.Length; i++)
            {
                var entry = settings.FindAssetEntry(guids[i]) ?? settings.CreateOrMoveEntry(guids[i], settings.DefaultGroup);
                entry.SetAddress("scripts/" + names[i], true);
                // The optional script deliberately stays outside the startup module label.
                entry.SetLabel(ModuleLabel, names[i] == "shared" || names[i] == "sample_component");
                EditorUtility.SetDirty(entry.parentGroup);
            }
            var prefabEntry = settings.FindAssetEntry(prefabGuid) ?? settings.CreateOrMoveEntry(prefabGuid, settings.DefaultGroup);
            prefabEntry.SetAddress(PrefabAddress, true);
            EditorUtility.SetDirty(prefabEntry.parentGroup);
            InventorySampleSetup.Setup(settings);
            StageNineSampleSetup.Setup(settings);
            StageTenSampleSetup.Setup(settings);
            StageEighteenSampleSetup.Setup(settings);
            StageNineteenSampleSetup.Setup(settings);
            PriorityOneSampleSetup.Setup(settings);
            PriorityTwoSampleSetup.Setup(settings);
            PriorityThreeSampleSetup.Setup(settings);
            PrioritySixSampleSetup.Setup(settings);
            PrioritySevenSampleSetup.Setup(settings);
            PriorityEightSampleSetup.Setup(settings);
            CompletionTwoPriorityFiveSetup.Setup(settings);
            CompletionThreePriorityFourSetup.Setup(settings);
            foreach (var name in NetworkMapNames) EnsureScene("Assets/Horizen/Samples/" + name + ".unity");
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();

            // Preserve other valid scene entries; remove missing paths so a fresh checkout can build.
            var others = EditorBuildSettings.scenes.Where(scene => scene.path != ScenePath && !LevelNames.Any(name => scene.path == "Assets/Horizen/Samples/" + name + ".unity") &&
                AssetDatabase.LoadAssetAtPath<SceneAsset>(scene.path) != null && !NetworkMapNames.Any(name => scene.path == "Assets/Horizen/Samples/" + name + ".unity"));
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) }
                .Concat(NetworkMapNames.Select(name => new EditorBuildSettingsScene("Assets/Horizen/Samples/" + name + ".unity", true)))
                .Concat(others).ToArray();
            Debug.Log("[Horizen] Sample installed. Open Assets/Horizen/Samples/Bootstrap.unity and press Play. Build Addressables before building the player.");
        }

        [MenuItem("Horizen/Setup Sample Game", true)]
        private static bool CanSetup() => !EditorApplication.isPlayingOrWillChangePlaymode;

        private static void EnsureScene(string path)
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null)
            {
                return;
            }

            var active = EditorSceneManager.GetActiveScene();
            var replaceUntitled = Application.isBatchMode && EditorSceneManager.sceneCount == 1 &&
                string.IsNullOrEmpty(active.path) && !active.isDirty;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                replaceUntitled ? NewSceneMode.Single : NewSceneMode.Additive);
            try
            {
                if (!EditorSceneManager.SaveScene(scene, path))
                {
                    throw new InvalidOperationException("Could not save the sample scene.");
                }
            }
            finally
            {
                if (!replaceUntitled) EditorSceneManager.CloseScene(scene, true);
            }
        }
    }
}
