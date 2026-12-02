using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using GreedyVox.NetCode;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.Compilation;
using UnityEditor.PackageManager;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEngine;

namespace Horizen.Editor
{
    /// <summary>Read-only dependency closure and review ledger for the selected Unity player compilation.</summary>
    internal static class DeploymentAudit
    {
        private static readonly Regex LegacyName = new Regex(@"(?:Photon|ExitGames|BehaviorDesigner|Behavior[ _-]Designer|PhotonPUN)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex LegacySource = new Regex(@"\b(?:using\s+(?:global::)?(?:Photon\.|ExitGames\.|BehaviorDesigner\.|Opsive\.BehaviorDesigner\.)|PhotonNetwork\b|PhotonView\b|MonoBehaviourPun\b|BehaviorDesigner\.Runtime\b)", RegexOptions.Compiled);
        private static readonly Regex Ingress = new Regex(@"\b(?:Rpc\s*\(|ServerRpc\b|ClientRpc\b|RegisterNamedMessageHandler\s*\(|RegisterUnnamedMessageHandler\s*\(|OnUnnamedMessage\s*\+=|ConnectionApprovalCallback\s*[+=])", RegexOptions.Compiled);
        private static readonly Regex ScriptGuid = new Regex(@"^\s*m_Script:\s*\{fileID:\s*11500000,\s*guid:\s*([0-9a-fA-F]{32}),", RegexOptions.Compiled);
        private static readonly Regex SerializedLegacyType = new Regex(@"(?:BehaviorDesigner\.Runtime\.|Opsive\.BehaviorDesigner\.|Photon\.Pun\.|ExitGames\.Client\.Photon\.)", RegexOptions.Compiled);
        private static string ReportDirectory => Path.Combine("Library", "Horizen");
        private static string LedgerPath => Path.Combine(ReportDirectory, "VendorReview.json");

        private static bool Legacy(string path) => LegacyName.IsMatch(path.Replace('\\', '/'));

        /// <summary>Includes scene, explicit Addressable, and Addressable folder dependency closures.</summary>
        internal static IEnumerable<string> FindLegacyDependencies()
        {
            var issues = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var package in PackageInfo.GetAllRegisteredPackages())
                if (Legacy(package.name) || Legacy(package.displayName ?? "")) issues.Add("Registered legacy package candidate: " + package.name);
            foreach (var plugin in PluginImporter.GetAllImporters())
                if (plugin.GetCompatibleWithPlatform(EditorUserBuildSettings.activeBuildTarget) && Legacy(plugin.assetPath)) issues.Add("Player-compatible legacy plugin: " + plugin.assetPath);
            foreach (var assembly in CompilationPipeline.GetAssemblies(AssembliesType.Player))
            {
                if (Legacy(assembly.name)) issues.Add("Legacy player assembly: " + assembly.name);
                foreach (var reference in assembly.assemblyReferences)
                    if (Legacy(reference.name)) issues.Add("Legacy player reference: " + assembly.name + " -> " + reference.name);
                foreach (var reference in assembly.compiledAssemblyReferences)
                    if (Legacy(Path.GetFileNameWithoutExtension(reference))) issues.Add("Legacy precompiled reference: " + assembly.name + " -> " + reference);
                foreach (var path in assembly.sourceFiles)
                {
                    var source = ResolveSourcePath(path);
                    if (!File.Exists(source)) { issues.Add("Unavailable player source: " + path); continue; }
                    var line = 0;
                    foreach (var value in File.ReadLines(source))
                    {
                        line++;
                        if (!value.TrimStart().StartsWith("//", StringComparison.Ordinal) && LegacySource.IsMatch(value)) issues.Add("Legacy source candidate: " + path + ":" + line);
                    }
                }
            }
            var roots = new SortedSet<string>(EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path), StringComparer.Ordinal);
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null) issues.Add("Addressables settings unavailable.");
            else
            {
                var paths = AssetDatabase.GetAllAssetPaths();
                foreach (var entry in settings.groups.Where(group => group != null).SelectMany(group => group.entries))
                {
                    var path = AssetDatabase.GUIDToAssetPath(entry.guid);
                    if (string.IsNullOrEmpty(path)) { issues.Add("Unresolved Addressable: " + entry.address); continue; }
                    if (AssetDatabase.IsValidFolder(path))
                    {
                        foreach (var child in paths.Where(value => value.StartsWith(path + "/", StringComparison.Ordinal) && !AssetDatabase.IsValidFolder(value))) roots.Add(child);
                    }
                    else roots.Add(path);
                }
            }
            foreach (var path in AssetDatabase.GetAllAssetPaths())
                if ((path.StartsWith("Assets/", StringComparison.Ordinal) || path.StartsWith("Packages/", StringComparison.Ordinal)) && path.Contains("/Resources/") && !path.Contains("/Editor/") && !AssetDatabase.IsValidFolder(path)) roots.Add(path);
            foreach (var asset in PlayerSettings.GetPreloadedAssets())
            {
                if (asset == null) { issues.Add("Null or unresolved preloaded asset."); continue; }
                var path = AssetDatabase.GetAssetPath(asset);
                if (!string.IsNullOrEmpty(path)) roots.Add(path);
            }
            var closure = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var root in roots)
            {
                if (Legacy(root)) issues.Add("Legacy content root: " + root);
                foreach (var dependency in AssetDatabase.GetDependencies(root, true))
                {
                    closure.Add(dependency);
                    if (Legacy(dependency)) issues.Add("Legacy serialized dependency: " + root + " -> " + dependency);
                }
            }
            foreach (var path in closure.Concat(roots).Distinct(StringComparer.Ordinal))
            {
                var extension = Path.GetExtension(path).ToLowerInvariant();
                if (extension != ".prefab" && extension != ".unity" && extension != ".asset" && extension != ".controller" && extension != ".overridecontroller" && extension != ".playable") continue;
                var file = ResolveSourcePath(path);
                if (!File.Exists(file)) continue;
                using var stream = File.OpenRead(file);
                var prefix = new byte[8];
                var length = stream.Read(prefix, 0, prefix.Length);
                var prefixText = Encoding.UTF8.GetString(prefix, 0, length).TrimStart('\uFEFF');
                if (!prefixText.StartsWith("%YAML", StringComparison.Ordinal)) continue;
                stream.Position = 0;
                using var reader = new StreamReader(stream);
                var header = reader.ReadLine();
                if (header == null || !header.StartsWith("%YAML", StringComparison.Ordinal)) continue;
                string line;
                var number = 1;
                while ((line = reader.ReadLine()) != null)
                {
                    number++;
                    var match = ScriptGuid.Match(line);
                    if (match.Success && string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(match.Groups[1].Value)))
                        issues.Add("Unresolved serialized MonoScript: " + path + ":" + number);
                    if (SerializedLegacyType.IsMatch(line)) issues.Add("Serialized legacy task/component type: " + path + ":" + number);
                }
            }
            return issues;
        }

        private static string ResolveSourcePath(string path)
        {
            if (File.Exists(path)) return path;
            var normalized = path.Replace('\\', '/');
            if (!normalized.StartsWith("Packages/", StringComparison.Ordinal)) return path;
            var package = PackageInfo.FindForAssetPath(normalized);
            if (package == null || !normalized.StartsWith(package.assetPath + "/", StringComparison.Ordinal)) return path;
            return Path.Combine(package.resolvedPath, normalized.Substring(package.assetPath.Length + 1));
        }

        [MenuItem("Horizen/Deployment/Audit Legacy Player Dependencies")]
        private static void AuditLegacy()
        {
            var issues = FindLegacyDependencies().ToArray();
            Directory.CreateDirectory(ReportDirectory);
            var path = Path.Combine(ReportDirectory, "LegacyPlayerDependencies.txt");
            File.WriteAllLines(path, new[] { "Conservative source and dependency scan; investigate false positives and missing native binaries.", "Candidates: " + issues.Length }.Concat(issues));
            Debug.Log("Horizen dependency audit: " + path);
        }

        [Serializable] private sealed class Review
        {
            public int schema = 2;
            public string fingerprint;
            public string reviewer;
            public Candidate[] entries;
        }

        [Serializable] private sealed class Candidate
        {
            public string id;
            public string source;
            public bool reviewed;
            public string notes;
        }

        private static string Hash(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>Hashes installed vendor sources, external project scripts, assembly definitions, binaries and project package lock.</summary>
        private static Review CurrentReview()
        {
            var package = PackageInfo.FindForAssembly(typeof(NetCodeManager).Assembly);
            if (package == null || !Directory.Exists(package.resolvedPath)) throw new InvalidOperationException("Installed NGO vendor source unavailable.");
            var entries = new List<Candidate>();
            var fingerprint = new StringBuilder("horizen-review-v2\n");
            // Scan installed Opsive/GreedyVox sources plus non-Horizen project scripts. The latter
            // can introduce native ingress that bypasses the engine's own Lua authority boundary.
            var roots = new SortedDictionary<string, string>(StringComparer.Ordinal)
            {
                ["Packages/" + package.name + "@" + package.version] = package.resolvedPath,
                ["Assets"] = Path.GetFullPath("Assets")
            };
            foreach (var installed in PackageInfo.GetAllRegisteredPackages())
                if (installed.name != package.name && (installed.name.IndexOf("opsive", StringComparison.OrdinalIgnoreCase) >= 0 || installed.name.IndexOf("greedyvox", StringComparison.OrdinalIgnoreCase) >= 0))
                    roots.Add("Packages/" + installed.name + "@" + installed.version, installed.resolvedPath);
            foreach (var root in roots)
            {
                if (!Directory.Exists(root.Value)) throw new InvalidOperationException("Review source unavailable: " + root.Key);
                foreach (var file in ReviewFiles(root.Value).OrderBy(value => value, StringComparer.Ordinal))
                {
                    var relative = root.Key + "/" + Path.GetRelativePath(root.Value, file).Replace('\\', '/');
                    if (relative.StartsWith("Assets/Horizen/", StringComparison.Ordinal)) continue;
                    var extension = Path.GetExtension(file).ToLowerInvariant();
                    if (extension != ".cs" && extension != ".asmdef" && extension != ".asmref" && extension != ".json" && extension != ".dll") continue;
                    fingerprint.Append(relative).Append(':').Append(ReleaseBuildInputs.HashFile(file)).Append('\n');
                    if (extension != ".cs") continue;
                    var line = 0;
                    foreach (var value in File.ReadLines(file))
                    {
                        line++;
                        if (value.TrimStart().StartsWith("//", StringComparison.Ordinal) || !Ingress.IsMatch(value)) continue;
                        var id = relative + ":" + line;
                        entries.Add(new Candidate { id = id, source = value.Trim(), notes = "" });
                    }
                }
            }
            foreach (var path in new[] { "Packages/manifest.json", "Packages/packages-lock.json" })
            {
                if (!File.Exists(path)) throw new InvalidOperationException("Package provenance unavailable: " + path);
                fingerprint.Append(path).Append(':').Append(Hash(File.ReadAllBytes(path))).Append('\n');
            }
            if (entries.Count == 0) throw new InvalidOperationException("No vendor ingress candidates; confirm source availability manually.");
            return new Review { fingerprint = Hash(Encoding.UTF8.GetBytes(fingerprint.ToString())), entries = entries.ToArray(), reviewer = "" };
        }

        private static IEnumerable<string> ReviewFiles(string root)
        {
            if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) throw new IOException("Review cannot traverse linked directory: " + root);
            foreach (var file in Directory.EnumerateFiles(root))
            {
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) throw new IOException("Review cannot traverse linked file: " + file);
                yield return file;
            }
            foreach (var directory in Directory.EnumerateDirectories(root))
                if (Path.GetFileName(directory) != ".git")
                    foreach (var file in ReviewFiles(directory)) yield return file;
        }

        [MenuItem("Horizen/Deployment/Generate Vendor Review Ledger")]
        private static void GenerateLedger()
        {
            Directory.CreateDirectory(ReportDirectory);
            if (File.Exists(LedgerPath)) throw new IOException("Move the previous review ledger before generating a new one; no existing review was overwritten.");
            File.WriteAllText(LedgerPath, JsonUtility.ToJson(CurrentReview(), true));
            Debug.LogWarning("Review every ingress entry in " + LedgerPath + ". Record reviewer and nonempty authorization notes for each candidate; this inventory does not certify safety.");
        }

        internal static string RequireVendorReview()
        {
            var expected = CurrentReview();
            if (!File.Exists(LedgerPath)) throw new InvalidOperationException("Generate and complete the vendor ingress review ledger first.");
            var reviewed = JsonUtility.FromJson<Review>(File.ReadAllText(LedgerPath));
            if (reviewed == null || reviewed.schema != 2 || reviewed.fingerprint != expected.fingerprint || string.IsNullOrWhiteSpace(reviewed.reviewer) || reviewed.entries == null || reviewed.entries.Length != expected.entries.Length)
                throw new InvalidOperationException("Vendor review is absent, incomplete or stale for this exact installed package and package lock.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in reviewed.entries)
                if (entry == null || !entry.reviewed || string.IsNullOrWhiteSpace(entry.notes) || !ids.Add(entry.id) || !expected.entries.Any(candidate => candidate.id == entry.id && candidate.source == entry.source))
                    throw new InvalidOperationException("Vendor review contains an unreviewed or mismatched ingress entry.");
            return expected.fingerprint;
        }
    }
}
