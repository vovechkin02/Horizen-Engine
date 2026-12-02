using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GreedyVox.NetCode;
using Horizen.Networking;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Compilation;
using UnityEditor.PackageManager;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEngine;

namespace Horizen.Editor
{
    /// <summary>Explicit migration tools for the installed NGO integration. No vendor files are changed on import.</summary>
    internal static class NetworkMigrationAudit
    {
        private const string PackageName = "com.greedyvox.ucc3u6ngo";
        private const string PunRoot = "Assets/Opsive/UltimateCharacterController/Add-Ons/Multiplayer/PhotonPUN";
        private const string PhotonRoot = "Assets/Photon";
        private static readonly Regex SourceReference = new Regex(@"\b(?:using\s+(?:Photon\.|ExitGames\.Client\.Photon|Opsive\.[\w.]*\.PhotonPUN)|PhotonNetwork\b|PhotonView\b|MonoBehaviourPun\b|PunNetworkInfo\b|PunCharacter\b|PunObjectPool\b)", RegexOptions.Compiled);

        private static bool PhotonPath(string path) => path.StartsWith(PunRoot + "/", StringComparison.OrdinalIgnoreCase) || path.StartsWith(PhotonRoot + "/", StringComparison.OrdinalIgnoreCase);
        private static bool PhotonAssembly(string name) => name.IndexOf("Photon", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("ExitGames", StringComparison.OrdinalIgnoreCase) >= 0;

        private static NamedBuildTarget SelectedNamedTarget()
        {
            var group = EditorUserBuildSettings.selectedBuildTargetGroup;
            return group == BuildTargetGroup.Standalone && EditorUserBuildSettings.standaloneBuildSubtarget == StandaloneBuildSubtarget.Server
                ? NamedBuildTarget.Server : NamedBuildTarget.FromBuildTargetGroup(group);
        }

        [MenuItem("Horizen/Networking/Audit Photon Dependencies")]
        private static void Audit()
        {
            var results = new SortedSet<string>(StringComparer.Ordinal);
            var package = PackageInfo.FindForAssembly(typeof(NetCodeManager).Assembly);
            results.Add("NGO integration: " + (package == null ? "not resolved" : package.name + " " + package.version + " " + package.resolvedPath));
            foreach (var assembly in CompilationPipeline.GetAssemblies())
            {
                if (PhotonAssembly(assembly.name)) continue;
                foreach (var reference in assembly.assemblyReferences)
                    if (PhotonAssembly(reference.name)) results.Add("Assembly reference: " + assembly.name + " -> " + reference.name);
                foreach (var file in assembly.sourceFiles)
                {
                    if (PhotonPath(file.Replace('\\', '/')) || !File.Exists(file)) continue;
                    var line = 0;
                    foreach (var value in File.ReadLines(file))
                    {
                        line++;
                        if (!value.TrimStart().StartsWith("//", StringComparison.Ordinal) && SourceReference.IsMatch(value))
                            results.Add($"Source candidate: {file}:{line}: {value.Trim()}");
                    }
                }
            }
            // Serialized dependencies are especially important: deleting the add-on can otherwise leave missing scripts.
            foreach (var path in AssetDatabase.GetAllAssetPaths())
            {
                if (!path.StartsWith("Assets/", StringComparison.Ordinal) || PhotonPath(path) ||
                    !(path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase))) continue;
                foreach (var dependency in AssetDatabase.GetDependencies(path, false))
                    if (PhotonPath(dependency)) results.Add("Serialized dependency: " + path + " -> " + dependency);
            }
            var target = SelectedNamedTarget();
            results.Add("Selected target symbols: " + PlayerSettings.GetScriptingDefineSymbols(target));
            results.Add("PUN directory exists: " + Directory.Exists(PunRoot));
            results.Add("Photon directory exists: " + Directory.Exists(PhotonRoot));
            var directory = Path.Combine("Library", "Horizen");
            Directory.CreateDirectory(directory);
            var output = Path.Combine(directory, "NetworkMigrationAudit.txt");
            File.WriteAllLines(output, results);
            Debug.Log("Horizen NGO migration audit written to " + output + ". Review source candidates and serialized dependencies before removing vendor assets. Auto-referenced assemblies may appear even when no source directly calls them.");
        }

        /// <summary>Checks the selected player compilation and build-scene dependency closure for Photon remnants.</summary>
        [MenuItem("Horizen/Networking/Check NGO-only Player Readiness")]
        private static void CheckPlayerReadiness() => RequirePlayerReadiness(SelectedNamedTarget());

        internal static void RequirePlayerReadiness(NamedBuildTarget target)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) throw new InvalidOperationException("Exit Play Mode and finish compilation first.");
            var failures = new SortedSet<string>(StringComparer.Ordinal);
            if (Directory.Exists(PunRoot)) failures.Add("PUN add-on directory remains in Assets.");
            if (Directory.Exists(PhotonRoot)) failures.Add("Photon directory remains in Assets.");
            var symbols = PlayerSettings.GetScriptingDefineSymbols(target).Split(';');
            if (!symbols.Contains("ULTIMATE_CHARACTER_CONTROLLER_MULTIPLAYER")) failures.Add("Missing generic UCC multiplayer symbol.");
            foreach (var symbol in symbols.Where(s => s.StartsWith("PHOTON_", StringComparison.Ordinal) || s.StartsWith("PUN_", StringComparison.Ordinal) || s == "ULTIMATE_CHARACTER_CONTROLLER_MULTIPLAYER_BD_AI")) failures.Add("Legacy symbol: " + symbol);
            foreach (var assembly in CompilationPipeline.GetAssemblies(AssembliesType.Player))
            {
                if (PhotonAssembly(assembly.name)) failures.Add("Player assembly: " + assembly.name);
                foreach (var reference in assembly.assemblyReferences)
                    if (PhotonAssembly(reference.name)) failures.Add("Player assembly reference: " + assembly.name + " -> " + reference.name);
                foreach (var reference in assembly.compiledAssemblyReferences)
                    if (PhotonAssembly(Path.GetFileNameWithoutExtension(reference))) failures.Add("Precompiled player reference: " + assembly.name + " -> " + reference);
            }
            foreach (var scene in EditorBuildSettings.scenes.Where(s => s.enabled))
                foreach (var dependency in AssetDatabase.GetDependencies(scene.path, true))
                    if (PhotonPath(dependency)) failures.Add("Build scene dependency: " + scene.path + " -> " + dependency);
            var package = PackageInfo.FindForAssembly(typeof(NetCodeManager).Assembly);
            if (package == null || package.name != PackageName) failures.Add("GreedyVox NGO integration could not be resolved.");
            foreach (var issue in DeploymentAudit.FindLegacyDependencies()) failures.Add(issue);
            Audit();
            var path = Path.Combine("Library", "Horizen", "NgoPlayerReadiness.txt");
            File.WriteAllLines(path, new[] { "Static selected-target check; not a security or successful-build certification.", "Native authorization and actual Addressables/player execution need separate qualification." }.Concat(failures));
            if (failures.Count != 0) throw new InvalidOperationException("NGO-only readiness has " + failures.Count + " blockers. See " + path);
            Debug.Log("No Photon blockers found by selected-target static checks. Complete vendor security review and standalone qualification separately.");
        }

        [MenuItem("Horizen/Networking/Prepare Embedded NGO Integration")]
        private static void Prepare() => PrepareEmbedded(false);

        [MenuItem("Horizen/Networking/Prepare Hardened Embedded NGO Integration")]
        private static void PrepareHardened() => PrepareEmbedded(true);

        private static void PrepareEmbedded(bool hardened)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) throw new InvalidOperationException("Exit Play Mode and finish compilation first.");
            var package = PackageInfo.FindForAssembly(typeof(NetCodeManager).Assembly);
            if (package == null || package.name != PackageName || package.version != "1.0.3")
                throw new InvalidOperationException("This migration patch targets the inspected GreedyVox 1.0.3 package only.");
            var destination = Path.GetFullPath(Path.Combine("Packages", PackageName));
            if (Directory.Exists(destination)) throw new InvalidOperationException("Embedded package already exists. Review its source and apply the documented patch manually if needed.");
            var relative = Path.Combine("Runtime", "Scripts", "NetCodeManager.cs");
            var source = File.ReadAllText(Path.Combine(package.resolvedPath, relative)).Replace("\r\n", "\n");
            const string oldBlock = "#if UNITY_EDITOR\n                    UnityEditor.EditorApplication.isPlaying = false;\n#else\n                    Application.Quit();\n#endif";
            if (source.Split(new[] { oldBlock }, StringSplitOptions.None).Length != 2)
                throw new InvalidOperationException("Disconnect handler no longer matches the inspected revision. No files were changed.");
            if (hardened) VendorSecurityPatch.ValidateSource(package.resolvedPath);
            var explanation = "Copy the installed GreedyVox package into Packages and remove its automatic application quit on client disconnect. The package cache and Photon assets remain untouched. Commit or back up the project first.";
            if (hardened) explanation += " Also reject remote native rigidbody force and client-to-server native look updates. This deliberately requires server-owned UCC simulation and is not a complete security review.";
            if (!EditorUtility.DisplayDialog("Embed NGO integration", explanation, "Prepare", "Cancel")) return;
            var staging = Path.Combine(Path.GetFullPath("Temp"), "HorizenNgo-" + Guid.NewGuid().ToString("N"));
            try
            {
                CopyTree(package.resolvedPath, staging);
                if (hardened) VendorSecurityPatch.Apply(staging);
                File.WriteAllText(Path.Combine(staging, relative), source.Replace(oldBlock, "// Horizen owns the application/session lifecycle; return to the game on disconnect.\n                    Debug.Log(\"NGO client disconnected.\");"));
                Directory.Move(staging, destination);
                Debug.Log("Prepared embedded NGO integration at " + destination + ". Reopen Unity to resolve the embedded package, then run the audit and tests. No Photon assets have been deleted.");
                AssetDatabase.Refresh();
            }
            finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
        }

        private static void CopyTree(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            foreach (var file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
            foreach (var folder in Directory.GetDirectories(source))
                if (Path.GetFileName(folder) != ".git") CopyTree(folder, Path.Combine(destination, Path.GetFileName(folder)));
        }

        [MenuItem("Horizen/Networking/Set NGO-only Symbols for Selected Target")]
        private static void SetSymbols()
        {
            if (Directory.Exists(PunRoot) || Directory.Exists(PhotonRoot)) throw new InvalidOperationException("Migrate dependent assets and move the PUN/Photon directories outside the project before changing symbols.");
            if (!EditorUtility.DisplayDialog("NGO-only scripting symbols", "Remove Photon/PUN and Behavior Designer multiplayer symbols for the selected build target, retaining the generic UCC multiplayer symbol?", "Apply", "Cancel")) return;
            var target = SelectedNamedTarget();
            var symbols = PlayerSettings.GetScriptingDefineSymbols(target).Split(';').Where(s => !string.IsNullOrWhiteSpace(s) && !s.StartsWith("PHOTON_", StringComparison.Ordinal) && !s.StartsWith("PUN_", StringComparison.Ordinal) && s != "ULTIMATE_CHARACTER_CONTROLLER_MULTIPLAYER_BD_AI").ToList();
            if (!symbols.Contains("ULTIMATE_CHARACTER_CONTROLLER_MULTIPLAYER")) symbols.Add("ULTIMATE_CHARACTER_CONTROLLER_MULTIPLAYER");
            PlayerSettings.SetScriptingDefineSymbols(target, string.Join(";", symbols.Distinct()));
        }

        [MenuItem("Horizen/Networking/Validate Selected Network Prefab")]
        private static void ValidateSelection()
        {
            var prefab = Selection.activeObject as GameObject;
            NetworkPrefabValidation.Validate(prefab);
            Debug.Log("Horizen NGO prefab contract validated: " + prefab.name, prefab);
        }
    }
}
