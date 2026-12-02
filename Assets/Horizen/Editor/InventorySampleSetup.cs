using System;
using System.Linq;
using Opsive.UltimateCharacterController.Inventory;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;

namespace Horizen.Editor
{
    /// <summary>Creates repeatable, project-local native inventory sample assets and registers their addresses.</summary>
    internal static class InventorySampleSetup
    {
        private const string Directory = "Assets/Horizen/Samples/Inventory";

        internal static void Setup(AddressableAssetSettings settings)
        {
            if (!AssetDatabase.IsValidFolder(Directory)) AssetDatabase.CreateFolder("Assets/Horizen/Samples", "Inventory");
            var category = GetOrCreate("SampleCategory", () => Category.Create("Sample Items"));
            var stack = GetOrCreate("SampleSupplies", () =>
            {
                var item = ScriptableObject.CreateInstance<ItemType>();
                item.name = "SampleSupplies";
                item.ID = 7001;
                item.CategoryIDs = new[] { category.ID };
                item.Capacity = 10;
                item.Prefabs = Array.Empty<GameObject>();
                return item;
            });
            var collection = GetOrCreate("SampleCollection", () =>
            {
                var asset = ScriptableObject.CreateInstance<ItemCollection>();
                asset.Categories = new[] { category };
                asset.ItemTypes = new[] { stack };
                return asset;
            });
            var rule = GetOrCreate("SampleSetRule", () =>
            {
                var asset = ScriptableObject.CreateInstance<CategoryItemSetRule>();
                asset.ItemCategorySlots = new[] { category };
                return asset;
            });
            Register(settings, stack, "items/definitions/sample-supplies");
            Register(settings, collection, "items/collections/horizen-sample");
            Register(settings, rule, "items/rules/horizen-sample");
        }

        private static T GetOrCreate<T>(string name, Func<T> create) where T : ScriptableObject
        {
            var path = Directory + "/" + name + ".asset";
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing is T asset) return asset;
            if (existing != null) throw new InvalidOperationException("Unexpected asset type at " + path);
            var result = create();
            AssetDatabase.CreateAsset(result, path);
            return result;
        }

        private static void Register(AddressableAssetSettings settings, UnityEngine.Object asset, string address)
        {
            var guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset));
            if (settings.groups.Where(group => group != null).SelectMany(group => group.entries).Any(entry => entry.address == address && entry.guid != guid))
                throw new InvalidOperationException("Conflicting sample inventory address: " + address);
            var entry = settings.FindAssetEntry(guid) ?? settings.CreateOrMoveEntry(guid, settings.DefaultGroup);
            entry.SetAddress(address, true);
            EditorUtility.SetDirty(entry.parentGroup);
        }
    }
}
