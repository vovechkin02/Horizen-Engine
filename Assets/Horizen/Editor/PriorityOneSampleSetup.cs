using System;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;

namespace Horizen.Editor
{
    /// <summary>Creates a minimal clean joint hierarchy for the explicit ragdoll construction regression.</summary>
    internal static class PriorityOneSampleSetup
    {
        internal static void Setup(AddressableAssetSettings settings)
        {
            const string path = "Assets/Horizen/Samples/Prefabs/RagdollRig.prefab";
            const string address = "prefabs/horizen-ragdoll-rig";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                var root = new GameObject("RagdollRig");
                try
                {
                    var hips = new GameObject("Hips");
                    hips.transform.SetParent(root.transform, false);
                    hips.transform.localPosition = Vector3.up * 0.8f;
                    var spine = new GameObject("Spine");
                    spine.transform.SetParent(hips.transform, false);
                    spine.transform.localPosition = Vector3.up * 0.4f;
                    prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
                    if (prefab == null) throw new InvalidOperationException("Failed to save ragdoll rig.");
                }
                finally { UnityEngine.Object.DestroyImmediate(root); }
            }
            if (prefab.transform.Find("Hips/Spine") == null || prefab.GetComponentsInChildren<Rigidbody>(true).Length != 0) throw new InvalidOperationException("Invalid sample rig.");
            var guid = AssetDatabase.AssetPathToGUID(path);
            if (settings.groups.Where(group => group != null).SelectMany(group => group.entries).Any(entry => entry.address == address && entry.guid != guid))
                throw new InvalidOperationException("Conflicting ragdoll rig address.");
            var asset = settings.FindAssetEntry(guid) ?? settings.CreateOrMoveEntry(guid, settings.DefaultGroup);
            asset.SetAddress(address, true);
            EditorUtility.SetDirty(asset.parentGroup);
        }
    }
}
