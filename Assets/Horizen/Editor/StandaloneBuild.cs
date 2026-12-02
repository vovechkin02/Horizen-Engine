using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.Build.Reporting;
using UnityEditor.Build;
using Horizen.Configuration;
using UnityEngine;

namespace Horizen.Editor
{
    /// <summary>Explicit standalone build command for the active desktop build target and default scene list.</summary>
    public static class StandaloneBuild
    {
        [MenuItem("Horizen/Development/Build Standalone Player")]
        private static void BuildFromMenu()
        {
            var target = EditorUserBuildSettings.activeBuildTarget;
            var extension = Extension(target);
            var output = EditorUtility.SaveFilePanel("Build Horizen player", "", "Horizen", extension.TrimStart('.'));
            if (string.IsNullOrEmpty(output)) return;
            Build(output, false, false, false);
        }

        /// <summary>Batch-mode entry point. Pass -horizenBuildOutput and optionally -horizenDevelopment.</summary>
        public static void BuildFromCommandLine()
        {
            var args = Environment.GetCommandLineArgs();
            var index = Array.IndexOf(args, "-horizenBuildOutput");
            if (index < 0 || index + 1 >= args.Length || args[index + 1].StartsWith("-", StringComparison.Ordinal))
                throw new ArgumentException("Pass -horizenBuildOutput followed by the standalone player path.");
            var server = args.Contains("-horizenServer");
            var release = args.Contains("-horizenRelease");
            Build(args[index + 1], args.Contains("-horizenDevelopment"), server, release || server || args.Contains("-horizenNgoOnly"), release);
        }

        [MenuItem("Horizen/Deployment/Build NGO-only Dedicated Server")]
        private static void BuildServerFromMenu()
        {
            var extension = Extension(EditorUserBuildSettings.activeBuildTarget);
            var output = EditorUtility.SaveFilePanel("Build dedicated server", "", "HorizenServer", extension.TrimStart('.'));
            if (!string.IsNullOrEmpty(output)) Build(output, false, true, true);
        }

        private static string Extension(BuildTarget target)
        {
            return target switch
            {
                BuildTarget.StandaloneWindows64 => ".exe",
                BuildTarget.StandaloneLinux64 => ".x86_64",
                BuildTarget.StandaloneOSX => ".app",
                _ => throw new NotSupportedException("Select a Windows 64-bit, Linux 64-bit or macOS standalone build target first.")
            };
        }

        private static void Build(string output, bool development, bool server, bool ngoOnly, bool release = false)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                throw new InvalidOperationException("Stop Play Mode and finish compilation before building.");
            var target = EditorUserBuildSettings.activeBuildTarget;
            var extension = Extension(target);
            if (server && target != BuildTarget.StandaloneLinux64 && target != BuildTarget.StandaloneWindows64)
                throw new NotSupportedException("Dedicated-server tooling supports Linux and Windows 64-bit targets.");
            var subtarget = server ? StandaloneBuildSubtarget.Server : StandaloneBuildSubtarget.Player;
            if (EditorUserBuildSettings.standaloneBuildSubtarget != subtarget)
                throw new InvalidOperationException("Select the matching Standalone subtarget before building (including Addressables and compilation). In batch mode use -standaloneBuildSubtarget Server or Player.");
            output = Path.GetFullPath(output);
            if (!output.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) output += extension;
            var project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            foreach (var folder in new[] { "Assets", "Packages", "Library", "ProjectSettings" })
            {
                var restricted = Path.Combine(project, folder) + Path.DirectorySeparatorChar;
                if (output.StartsWith(restricted, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Build outside project source and cache directories.");
            }
            var dataDirectory = Path.Combine(Path.GetDirectoryName(output), Path.GetFileNameWithoutExtension(output) + "_Data");
            if (File.Exists(output) || Directory.Exists(output) || Directory.Exists(dataDirectory) || File.Exists(output + ".horizen-build.json"))
                throw new IOException("Choose a new player output path rather than overwrite an existing build.");
            var manifestAsset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Horizen/Resources/Horizen/game.json");
            if (manifestAsset == null) throw new InvalidOperationException("Missing Horizen game manifest.");
            var manifest = GameManifest.Parse(manifestAsset.text);
            var manifestFingerprint = ReleaseBuildInputs.HashFile(Path.Combine(project, "Assets/Horizen/Resources/Horizen/game.json"));
            if (release)
            {
                if (development || target == BuildTarget.StandaloneOSX || manifest.deployment.networkPolicy != "recipeDirect" || !manifest.deployment.requireSignedAdmission || !manifest.deployment.exitOnFault)
                    throw new InvalidOperationException("Release requires a nondevelopment Windows/Linux build, recipeDirect, signed-only admission and exitOnFault.");
                if (!server && manifest.deployment.requireHeadless) throw new InvalidOperationException("The player manifest cannot require headless execution.");
                var directory = Path.GetDirectoryName(output);
                if (directory == project || directory.StartsWith(project + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
                    throw new IOException("Release builds need a new or empty dedicated output directory outside the project.");
                for (var parent = new DirectoryInfo(directory); parent != null; parent = parent.Parent)
                    if (parent.Exists && (parent.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Release output cannot traverse a symbolic link or reparse point.");
            }
            var fingerprint = string.Empty;
            if (ngoOnly)
            {
                NetworkMigrationAudit.RequirePlayerReadiness(server ? NamedBuildTarget.Server : NamedBuildTarget.Standalone);
                fingerprint = DeploymentAudit.RequireVendorReview();
            }
            if (ProjectValidation.ValidateContent() != 0) throw new InvalidOperationException("Project validation reported errors.");
            var scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
            if (scenes.Length == 0 || scenes.Any(path => AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null))
                throw new InvalidOperationException("The enabled default build scene list is invalid.");
            AddressableAssetSettings.BuildPlayerContent(out var result);
            if (result == null || !string.IsNullOrEmpty(result.Error))
                throw new InvalidOperationException("Addressables build failed: " + result?.Error);
            var inputs = release ? ReleaseBuildInputs.Capture(project) : "";
            var contentFingerprint = release ? ReleaseBuildInputs.Capture(project, false) : "";
            var packageLock = release ? ReleaseBuildInputs.HashFile(Path.Combine(project, "Packages/packages-lock.json")) : "";
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                target = target,
                subtarget = (int)subtarget,
                locationPathName = output,
                options = development ? BuildOptions.Development : BuildOptions.None
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException($"Standalone build failed: {report.summary.result} ({report.summary.totalErrors} errors).");
            if (release && (inputs != ReleaseBuildInputs.Capture(project) || manifestFingerprint != ReleaseBuildInputs.HashFile(Path.Combine(project, "Assets/Horizen/Resources/Horizen/game.json")) || fingerprint != DeploymentAudit.RequireVendorReview()))
                throw new InvalidOperationException("Release input or reviewed vendor source changed during build. Output is unqualified; rebuild in a new directory.");
            var provenance = new BuildProvenance
            {
                engine = GameManifest.EngineVersion, game = manifest.id, gameVersion = manifest.version,
                unity = Application.unityVersion, target = target.ToString(), subtarget = subtarget.ToString(),
                development = development, ngoOnly = ngoOnly, vendorFingerprint = fingerprint,
                release = release, protocol = GameManifest.NetworkProtocolVersion, entryPoint = manifest.scripts.entryPoint,
                requireSignedAdmission = manifest.deployment.requireSignedAdmission, inputFingerprint = inputs, contentFingerprint = contentFingerprint, packageLockFingerprint = packageLock, manifestFingerprint = manifestFingerprint,
                scriptingBackend = PlayerSettings.GetScriptingBackend(server ? NamedBuildTarget.Server : NamedBuildTarget.Standalone).ToString(),
                networkPolicy = manifest.deployment.networkPolicy, bytes = report.summary.totalSize.ToString(System.Globalization.CultureInfo.InvariantCulture), scenes = scenes,
                completedUtc = DateTime.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture)
            };
            File.WriteAllText(output + ".horizen-build.json", JsonUtility.ToJson(provenance, true));
            Debug.Log($"Horizen build completed: {output} ({report.summary.totalSize} bytes).");
        }
        [Serializable] private sealed class BuildProvenance
        {
            public string engine, game, gameVersion, unity, target, subtarget, vendorFingerprint, networkPolicy, bytes, completedUtc;
            public int protocol;
            public bool development, ngoOnly, release, requireSignedAdmission;
            public string entryPoint, inputFingerprint, contentFingerprint, packageLockFingerprint, manifestFingerprint, scriptingBackend;
            public string[] scenes;
        }
    }
}
