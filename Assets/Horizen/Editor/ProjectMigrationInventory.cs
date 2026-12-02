using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.PackageManager;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEngine;

namespace Horizen.Editor
{
    /// <summary>Inventories legacy content across the entire imported project, including assets outside player roots.</summary>
    public static class ProjectMigrationInventory
    {
        private static readonly Regex LegacyName = new Regex(@"(?:Photon|ExitGames|Behavior[ _-]?Designer)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        [Serializable]
        private sealed class Reference
        {
            public string asset, dependency;
        }

        [Serializable]
        private sealed class Inventory
        {
            public int schema = 1;
            public string unity, target, subtarget;
            public string[] legacyAssets, legacyPackages, playerBlockers;
            public Reference[] incomingReferences;
        }

        [MenuItem("Horizen/Deployment/Generate Project Migration Inventory")]
        public static void Generate()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                throw new InvalidOperationException("Exit Play Mode and finish compilation before auditing.");
            var paths = AssetDatabase.GetAllAssetPaths().Where(path => !AssetDatabase.IsValidFolder(path)).OrderBy(path => path, StringComparer.Ordinal).ToArray();
            var legacy = new HashSet<string>(paths.Where(path => LegacyName.IsMatch(path)), StringComparer.Ordinal);
            var references = new List<Reference>();
            foreach (var path in paths)
            {
                if (!path.StartsWith("Assets/", StringComparison.Ordinal) || legacy.Contains(path)) continue;
                var extension = Path.GetExtension(path).ToLowerInvariant();
                if (extension != ".prefab" && extension != ".unity" && extension != ".asset" && extension != ".controller" && extension != ".overridecontroller" && extension != ".playable") continue;
                // Transitive dependencies include nested prefabs and shared ScriptableObjects.
                foreach (var dependency in AssetDatabase.GetDependencies(path, true).Where(legacy.Contains).OrderBy(value => value, StringComparer.Ordinal))
                    references.Add(new Reference { asset = path, dependency = dependency });
            }
            var report = new Inventory
            {
                unity = Application.unityVersion,
                target = EditorUserBuildSettings.activeBuildTarget.ToString(),
                subtarget = EditorUserBuildSettings.standaloneBuildSubtarget.ToString(),
                legacyAssets = legacy.OrderBy(value => value, StringComparer.Ordinal).ToArray(),
                legacyPackages = PackageInfo.GetAllRegisteredPackages().Where(package => LegacyName.IsMatch(package.name) || LegacyName.IsMatch(package.displayName ?? "")).Select(package => package.name + "@" + package.version).OrderBy(value => value, StringComparer.Ordinal).ToArray(),
                incomingReferences = references.ToArray(),
                playerBlockers = DeploymentAudit.FindLegacyDependencies().ToArray()
            };
            Directory.CreateDirectory("Library/Horizen");
            var output = "Library/Horizen/ProjectMigrationInventory.json";
            File.WriteAllText(output, JsonUtility.ToJson(report, true));
            Debug.Log($"Migration inventory: {report.legacyAssets.Length} legacy-like assets, {report.legacyPackages.Length} packages, {references.Count} incoming dependency pairs. See {output}. Review candidates before moving or deleting assets.");
        }
    }
}
