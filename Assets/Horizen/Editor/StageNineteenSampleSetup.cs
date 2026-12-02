using System;
using System.Linq;
using Horizen.Development;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;

namespace Horizen.Editor
{
    /// <summary>Registers the bundled translation catalogs without modifying existing catalog content.</summary>
    internal static class StageNineteenSampleSetup
    {
        internal static void Setup(AddressableAssetSettings settings)
        {
            foreach (var locale in new[] { "en", "fr" })
            {
                var path = "Assets/Horizen/Samples/Localization/" + locale + ".json";
                var address = "localization/horizen-" + locale;
                var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
                if (asset == null) throw new InvalidOperationException("Missing sample catalog: " + path);
                ContentValidation.ValidateLocalization(asset.text);
                var guid = AssetDatabase.AssetPathToGUID(path);
                if (settings.groups.Where(group => group != null).SelectMany(group => group.entries).Any(entry => entry.address == address && entry.guid != guid)) throw new InvalidOperationException("Conflicting sample address: " + address);
                var entry = settings.FindAssetEntry(guid) ?? settings.CreateOrMoveEntry(guid, settings.DefaultGroup);
                entry.SetAddress(address, true);
                EditorUtility.SetDirty(entry.parentGroup);
            }
        }
    }
}
