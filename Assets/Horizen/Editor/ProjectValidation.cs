using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Configuration;
using Horizen.Development;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEngine;

namespace Horizen.Editor
{
    /// <summary>Explicit read-only editor checks for bootstrap, address registration and content syntax.</summary>
    internal static class ProjectValidation
    {
        [MenuItem("Horizen/Development/Validate Project")]
        private static void Validate() => ValidateContent();

        internal static int ValidateContent()
        {
            var issues = new List<string>();
            var scripts = new HashSet<string>(StringComparer.Ordinal);
            var translations = new HashSet<string>(StringComparer.Ordinal);
            GameManifest manifest = null;
            try
            {
                var asset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Horizen/Resources/Horizen/game.json");
                if (asset == null) throw new InvalidOperationException("Missing Horizen manifest.");
                manifest = GameManifest.Parse(asset.text);
            }
            catch (Exception exception) { issues.Add("Manifest: " + exception.Message); }
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null) issues.Add("No Addressables settings. Run Setup Sample Game or register game assets manually.");
            else
            {
                var entries = settings.groups.Where(group => group != null).SelectMany(group => group.entries).ToArray();
                foreach (var group in entries.GroupBy(entry => entry.address, StringComparer.Ordinal).Where(group => group.Count() > 1)) issues.Add("Duplicate Addressable address: " + group.Key);
                if (manifest != null)
                {
                    var entry = entries.FirstOrDefault(item => item.address == manifest.scripts.entryPoint);
                    if (entry == null) issues.Add("Missing entry address: " + manifest.scripts.entryPoint);
                    else
                    {
                        var path = AssetDatabase.GUIDToAssetPath(entry.guid);
                        if (AssetDatabase.LoadAssetAtPath<TextAsset>(path) == null) issues.Add("Entry is not a text asset: " + path);
                        else scripts.Add(path);
                    }
                    if (!string.IsNullOrEmpty(manifest.scripts.moduleLabel))
                    {
                        var modules = entries.Where(item => item.labels.Contains(manifest.scripts.moduleLabel)).ToArray();
                        if (modules.Length == 0) issues.Add("No explicit entries for module label: " + manifest.scripts.moduleLabel);
                        foreach (var module in modules)
                        {
                            var path = AssetDatabase.GUIDToAssetPath(module.guid);
                            if (!module.address.StartsWith(manifest.scripts.modulePrefix, StringComparison.Ordinal) || AssetDatabase.LoadAssetAtPath<TextAsset>(path) == null) issues.Add("Invalid labeled module: " + module.address);
                            else scripts.Add(path);
                        }
                    }
                }
                foreach (var entry in entries)
                {
                    var path = AssetDatabase.GUIDToAssetPath(entry.guid);
                    if (path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)) scripts.Add(path);
                    if (entry.address.StartsWith("localization/", StringComparison.Ordinal) && path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) translations.Add(path);
                }
            }
            foreach (var path in AssetDatabase.GetAllAssetPaths())
                if (path.StartsWith("Assets/Horizen/", StringComparison.Ordinal) && path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)) scripts.Add(path);
            foreach (var path in scripts.OrderBy(x => x, StringComparer.Ordinal))
            {
                try
                {
                    var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
                    if (asset == null) throw new InvalidOperationException("Missing imported TextAsset.");
                    ContentValidation.ValidateLua(asset.text, path);
                }
                catch (Exception exception) { issues.Add(path + ": " + exception.Message); }
            }
            foreach (var path in translations.OrderBy(x => x, StringComparer.Ordinal))
            {
                try
                {
                    var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
                    if (asset == null) throw new InvalidOperationException("Missing imported catalog.");
                    ContentValidation.ValidateLocalization(asset.text);
                }
                catch (Exception exception) { issues.Add(path + ": " + exception.Message); }
            }
            if (!EditorBuildSettings.scenes.Any(scene => scene.enabled && AssetDatabase.LoadAssetAtPath<SceneAsset>(scene.path) != null)) issues.Add("No enabled valid scene in the default build scene list (check active Build Profile too).");
            foreach (var issue in issues) Debug.LogError("[Horizen validation] " + issue);
            Debug.Log($"[Horizen validation] {scripts.Count} script(s), {translations.Count} catalog(s), {issues.Count} issue(s). Compile-only; no game Lua was executed.");
            return issues.Count;
        }
        [MenuItem("Horizen/Development/Validate Project", true)]
        private static bool CanValidate() => !EditorApplication.isPlayingOrWillChangePlaymode;
    }
}
