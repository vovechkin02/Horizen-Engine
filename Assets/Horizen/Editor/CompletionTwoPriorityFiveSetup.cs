using System;
using System.Linq;
using Horizen.Networking;
using Horizen.Networking.Characters;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;

namespace Horizen.Editor
{
    /// <summary>Registers a visual-only NGO carrier for dynamic recipe qualification.</summary>
    internal static class CompletionTwoPriorityFiveSetup
    {
        internal static void Setup(AddressableAssetSettings settings)
        {
            const string path = "Assets/Horizen/Samples/Prefabs/RecipeCarrier.prefab";
            const string address = "network/prefabs/recipe-carrier";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                var root = new GameObject("RecipeCarrier");
                try
                {
                    var visual = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                    UnityEngine.Object.DestroyImmediate(visual.GetComponent<Collider>());
                    visual.transform.SetParent(root.transform, false);
                    visual.transform.localPosition = Vector3.up;
                    root.AddComponent<NetworkObject>();
                    root.AddComponent<NetworkRecipeProxy>();
                    prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                finally { UnityEngine.Object.DestroyImmediate(root); }
            }
            NetworkPrefabValidation.Validate(prefab);
            NetworkRecipeProxy.ValidatePrefab(prefab);
            var guid = AssetDatabase.AssetPathToGUID(path);
            if (settings.groups.Where(group => group != null).SelectMany(group => group.entries).Any(entry => entry.address == address && entry.guid != guid)) throw new InvalidOperationException("Conflicting recipe carrier address.");
            var entry = settings.FindAssetEntry(guid) ?? settings.CreateOrMoveEntry(guid, settings.DefaultGroup);
            entry.SetAddress(address, true);
            EditorUtility.SetDirty(entry.parentGroup);
        }
    }
}
