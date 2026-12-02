using System;
using System.Linq;
using Horizen.Networking;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;

namespace Horizen.Editor
{
    /// <summary>Creates an ordinary NGO prefab for deterministic transport tests, without vendor character assets.</summary>
    internal static class StageTenSampleSetup
    {
        internal static void Setup(AddressableAssetSettings settings)
        {
            const string path = "Assets/Horizen/Samples/Prefabs/Stage10NetworkObject.prefab";
            const string address = "network/prefabs/sample";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                var root = new GameObject("Stage10NetworkObject");
                try
                {
                    root.AddComponent<NetworkObject>();
                    root.AddComponent<NetworkTransform>();
                    prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                finally { UnityEngine.Object.DestroyImmediate(root); }
            }
            NetworkPrefabValidation.Validate(prefab);
            var guid = AssetDatabase.AssetPathToGUID(path);
            if (settings.groups.Where(g => g != null).SelectMany(g => g.entries).Any(e => e.address == address && e.guid != guid))
                throw new InvalidOperationException("Conflicting sample network prefab address.");
            var entry = settings.FindAssetEntry(guid) ?? settings.CreateOrMoveEntry(guid, settings.DefaultGroup);
            entry.SetAddress(address, true);
            EditorUtility.SetDirty(entry.parentGroup);
        }
    }
}
