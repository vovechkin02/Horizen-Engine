using System;
using System.Linq;
using Horizen.Networking;
using Horizen.Networking.Inventory;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;

namespace Horizen.Editor
{
    /// <summary>Creates a native network loot prefab for session qualification.</summary>
    internal static class PriorityThreeSampleSetup
    {
        internal static void Setup(AddressableAssetSettings settings)
        {
            const string path = "Assets/Horizen/Samples/Prefabs/Priority3Loot.prefab";
            const string address = "network/prefabs/priority3-loot";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                var root = GameObject.CreatePrimitive(PrimitiveType.Cube);
                root.name = "Priority3Loot";
                try
                {
                    root.transform.localScale = Vector3.one * 0.3f;
                    UnityEngine.Object.DestroyImmediate(root.GetComponent<Collider>());
                    root.AddComponent<NetworkObject>();
                    root.AddComponent<NetworkTransform>();
                    root.AddComponent<NetworkLoot>();
                    prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                finally { UnityEngine.Object.DestroyImmediate(root); }
            }
            NetworkPrefabValidation.Validate(prefab);
            if (prefab.GetComponent<NetworkLoot>() == null) throw new InvalidOperationException("Missing authored loot component.");
            var guid = AssetDatabase.AssetPathToGUID(path);
            if (settings.groups.Where(group => group != null).SelectMany(group => group.entries).Any(entry => entry.address == address && entry.guid != guid)) throw new InvalidOperationException("Conflicting loot address.");
            var entry = settings.FindAssetEntry(guid) ?? settings.CreateOrMoveEntry(guid, settings.DefaultGroup);
            entry.SetAddress(address, true);
            EditorUtility.SetDirty(entry.parentGroup);
        }
    }
}
