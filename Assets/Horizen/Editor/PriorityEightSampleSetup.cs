using System;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using UnityEngine.UIElements;

namespace Horizen.Editor
{
    /// <summary>Registers authored UI and compute qualification assets.</summary>
    internal static class PriorityEightSampleSetup
    {
        internal static void Setup(AddressableAssetSettings settings)
        {
            Register<VisualTreeAsset>(settings, "Assets/Horizen/Samples/Presentation/Priority8Row.uxml", "ui/horizen-row");
            Register<ComputeShader>(settings, "Assets/Horizen/Samples/Presentation/Priority8Double.compute", "compute/horizen-double");
        }
        private static void Register<T>(AddressableAssetSettings settings, string path, string address) where T : UnityEngine.Object
        {
            if (AssetDatabase.LoadAssetAtPath<T>(path) == null) throw new InvalidOperationException("Missing sample asset: " + path);
            var guid = AssetDatabase.AssetPathToGUID(path);
            if (settings.groups.Where(group => group != null).SelectMany(group => group.entries).Any(entry => entry.address == address && entry.guid != guid))
                throw new InvalidOperationException("Conflicting sample address: " + address);
            var entry = settings.FindAssetEntry(guid) ?? settings.CreateOrMoveEntry(guid, settings.DefaultGroup);
            entry.SetAddress(address, true);
            EditorUtility.SetDirty(entry.parentGroup);
        }
    }
}
