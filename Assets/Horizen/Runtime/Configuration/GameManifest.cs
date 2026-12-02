using System;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Horizen.Configuration
{
    /// <summary>Local, versioned configuration used before game code is loaded.</summary>
    [Serializable]
    public sealed class GameManifest
    {
        public const string ResourcePath = "Horizen/game";
        public const int SupportedSchemaVersion = 1;
        public const ushort NetworkProtocolVersion = 25;
        public const string EngineVersion = "0.19.30";

        public int schemaVersion;
        public string id;
        public string name;
        public string version;
        public string engineVersion;
        public ScriptSettings scripts;
        public RuntimeSettings settings;
        public AssetSettings assets;
        public DeploymentSettings deployment;

        /// <summary>Deserializes and validates the local manifest.</summary>
        public static GameManifest Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new ArgumentException("The game manifest is empty.", nameof(json));
            }

            var manifest = JsonUtility.FromJson<GameManifest>(json);
            if (manifest == null)
            {
                throw new ArgumentException("The game manifest must be an object.", nameof(json));
            }

            manifest.Validate();
            return manifest;
        }

        /// <summary>Loads the bootstrap configuration from the built-in Resources asset.</summary>
        public static GameManifest Load()
        {
            var asset = Resources.Load<TextAsset>(ResourcePath);
            if (asset == null)
            {
                throw new InvalidOperationException($"Missing Resources/{ResourcePath}.json.");
            }

            try
            {
                return Parse(asset.text);
            }
            finally
            {
                Resources.UnloadAsset(asset);
            }
        }

        /// <summary>Rejects incompatible or incomplete configuration before startup.</summary>
        public void Validate()
        {
            if (schemaVersion != SupportedSchemaVersion)
            {
                throw new ArgumentException($"Unsupported manifest schema: {schemaVersion}.");
            }

            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(version))
            {
                throw new ArgumentException("Game id, name, and version are required.");
            }

            if (engineVersion != EngineVersion && engineVersion != "0.1.0" && engineVersion != "0.2.0" && engineVersion != "0.3.0" && engineVersion != "0.4.0" && engineVersion != "0.5.0" && engineVersion != "0.6.0" && engineVersion != "0.7.0" && engineVersion != "0.8.0" && engineVersion != "0.9.0" && engineVersion != "0.10.0" && engineVersion != "0.11.0" && engineVersion != "0.12.0" && engineVersion != "0.13.0" && engineVersion != "0.14.0" && engineVersion != "0.15.0" && engineVersion != "0.16.0" && engineVersion != "0.17.0" && engineVersion != "0.18.0" && engineVersion != "0.19.0" && engineVersion != "0.19.1" && engineVersion != "0.19.2" && engineVersion != "0.19.3" && engineVersion != "0.19.4" && engineVersion != "0.19.5" && engineVersion != "0.19.6" && engineVersion != "0.19.7" && engineVersion != "0.19.8" && engineVersion != "0.19.9" && engineVersion != "0.19.10" && engineVersion != "0.19.11" && engineVersion != "0.19.12" && engineVersion != "0.19.13" && engineVersion != "0.19.14" && engineVersion != "0.19.15" && engineVersion != "0.19.16" && engineVersion != "0.19.17" && engineVersion != "0.19.18" && engineVersion != "0.19.19" && engineVersion != "0.19.20" && engineVersion != "0.19.21" && engineVersion != "0.19.22" && engineVersion != "0.19.23" && engineVersion != "0.19.24" && engineVersion != "0.19.25" && engineVersion != "0.19.26" && engineVersion != "0.19.27" && engineVersion != "0.19.28" && engineVersion != "0.19.29")
            {
                throw new ArgumentException($"This game requires engine {engineVersion}; installed: {EngineVersion}.");
            }

            if (scripts == null || string.IsNullOrWhiteSpace(scripts.entryPoint) ||
                scripts.entryPoint != scripts.entryPoint.Trim())
            {
                throw new ArgumentException("scripts.entryPoint must be an Addressables address.");
            }

            if (string.IsNullOrEmpty(scripts.entryFunction) ||
                !Regex.IsMatch(scripts.entryFunction, @"\A[A-Za-z_][A-Za-z0-9_]*\z"))
            {
                throw new ArgumentException("scripts.entryFunction must be a Lua identifier.");
            }

            scripts.modulePrefix = string.IsNullOrEmpty(scripts.modulePrefix) ? "scripts/" : scripts.modulePrefix;
            if (!Regex.IsMatch(scripts.modulePrefix, @"\A([A-Za-z_][A-Za-z0-9_]*/)+\z") ||
                (scripts.moduleLabel != null && scripts.moduleLabel != scripts.moduleLabel.Trim()))
            {
                throw new ArgumentException("Invalid script module prefix or label.");
            }
            deployment ??= new DeploymentSettings();
            if (deployment.networkPolicy != "development" && deployment.networkPolicy != "recipeDirect")
                throw new ArgumentException("Unknown deployment network policy.");
            if (deployment.requireSignedAdmission && deployment.networkPolicy != "recipeDirect")
                throw new ArgumentException("Signed-only deployment requires the recipeDirect network policy.");
            assets ??= new AssetSettings();
            assets.preloadLabels ??= Array.Empty<string>();
            foreach (var label in assets.preloadLabels)
            {
                if (string.IsNullOrWhiteSpace(label) || label != label.Trim())
                    throw new ArgumentException("Invalid preload label.");
            }

            if (settings == null || (settings.targetFrameRate != -1 &&
                (settings.targetFrameRate < 1 || settings.targetFrameRate > 1000)) ||
                float.IsNaN(settings.fixedTimeStep) || float.IsInfinity(settings.fixedTimeStep) ||
                settings.fixedTimeStep < 0.001f || settings.fixedTimeStep > 1f ||
                settings.instructionBudget < 1000 || settings.instructionBudget > 10000000 ||
                settings.startupTimeoutSeconds < 1 || settings.startupTimeoutSeconds > 600)
            {
                throw new ArgumentException("Invalid runtime settings; see the manifest reference.");
            }
        }

        /// <summary>Entry module selection.</summary>
        [Serializable]
        public sealed class ScriptSettings
        {
            public string entryPoint;
            public string entryFunction = "main";
            public string modulePrefix = "scripts/";
            public string moduleLabel;
        }

        /// <summary>Addressables labels retained for the game lifetime.</summary>
        [Serializable]
        public sealed class AssetSettings
        {
            public string[] preloadLabels = Array.Empty<string>();
        }

        /// <summary>Opt-in player deployment safeguards; legacy manifests use development networking.</summary>
        [Serializable]
        public sealed class DeploymentSettings
        {
            public string networkPolicy = "development";
            public bool requireSignedAdmission;
            public bool exitOnFault;
            public bool requireHeadless;
        }

        /// <summary>Runtime settings applied for the lifetime of the game.</summary>
        [Serializable]
        public sealed class RuntimeSettings
        {
            public int targetFrameRate = 60;
            public float fixedTimeStep = 0.02f;
            public bool runInBackground = true;
            public int instructionBudget = 100000;
            public int startupTimeoutSeconds = 60;
        }
    }
}
