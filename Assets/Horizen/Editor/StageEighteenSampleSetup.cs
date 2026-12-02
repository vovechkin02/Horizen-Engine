using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using UnityEngine.UIElements;

namespace Horizen.Editor
{
    /// <summary>Creates the sample panel and material fixture, registering only explicit sample assets.</summary>
    internal static class StageEighteenSampleSetup
    {
        private const string DirectoryPath = "Assets/Horizen/Samples/Presentation/";
        internal static void Setup(AddressableAssetSettings settings)
        {
            var theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(DirectoryPath + "HorizenTheme.tss");
            if (theme == null) throw new InvalidOperationException("Stage 18 runtime theme failed to import.");
            var panelPath = DirectoryPath + "HorizenPanel.asset";
            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(panelPath);
            if (panel == null)
            {
                if (File.Exists(panelPath)) throw new InvalidOperationException("Invalid existing panel asset.");
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                panel.themeStyleSheet = theme;
                panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                panel.referenceResolution = new Vector2Int(1280, 720);
                AssetDatabase.CreateAsset(panel, panelPath);
            }
            Register<PanelSettings>(settings, panelPath, "ui/horizen-panel");
            Register<VisualTreeAsset>(settings, DirectoryPath + "HorizenHud.uxml", "ui/horizen-hud");
            Register<StyleSheet>(settings, DirectoryPath + "HorizenHud.uss", "ui/horizen-hud-style");
            Register<AudioClip>(settings, DirectoryPath + "SampleTone.wav", "audio/horizen-tone");
            var materialPath = DirectoryPath + "SampleMaterial.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null)
            {
                if (File.Exists(materialPath)) throw new InvalidOperationException("Invalid existing sample material.");
                var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default");
                if (shader == null) throw new InvalidOperationException("No supported sample shader found.");
                material = new Material(shader); AssetDatabase.CreateAsset(material, materialPath);
            }
            var prefabPath = DirectoryPath + "SampleRenderer.prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null)
            {
                if (File.Exists(prefabPath)) throw new InvalidOperationException("Invalid existing sample renderer prefab.");
                var fixture = GameObject.CreatePrimitive(PrimitiveType.Cube);
                try
                {
                    fixture.name = "Stage18Renderer";
                    fixture.GetComponent<Renderer>().sharedMaterial = material;
                    if (PrefabUtility.SaveAsPrefabAsset(fixture, prefabPath) == null) throw new InvalidOperationException("Could not create sample renderer.");
                }
                finally { UnityEngine.Object.DestroyImmediate(fixture); }
            }
            Register<Material>(settings, materialPath, "materials/horizen-sample");
            Register<GameObject>(settings, prefabPath, "prefabs/horizen-renderer");
        }
        private static void Register<T>(AddressableAssetSettings settings, string path, string address) where T : UnityEngine.Object
        {
            if (AssetDatabase.LoadAssetAtPath<T>(path) == null) throw new InvalidOperationException("Missing sample asset: " + path);
            var guid = AssetDatabase.AssetPathToGUID(path);
            if (settings.groups.Where(group => group != null).SelectMany(group => group.entries).Any(entry => entry.address == address && entry.guid != guid))
                throw new InvalidOperationException("Conflicting sample address: " + address);
            var entry = settings.FindAssetEntry(guid) ?? settings.CreateOrMoveEntry(guid, settings.DefaultGroup);
            entry.SetAddress(address, true); EditorUtility.SetDirty(entry.parentGroup);
        }
    }
}
