using System.IO;
using System.Linq;
using Horizen.Gameplay.Animation;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;

namespace Horizen.Editor
{
    /// <summary>Creates native Playables qualification fixtures without modifying the project package list.</summary>
    internal static class PrioritySevenSampleSetup
    {
        internal static void Setup(AddressableAssetSettings settings)
        {
            const string path = "Assets/Horizen/Samples/Priority7Playable.asset";
            var fixture = AssetDatabase.LoadAssetAtPath<PrioritySevenPlayableAsset>(path);
            if (fixture == null)
            {
                if (File.Exists(path)) throw new System.InvalidOperationException("Invalid Playables fixture.");
                fixture = ScriptableObject.CreateInstance<PrioritySevenPlayableAsset>();
                AssetDatabase.CreateAsset(fixture, path);
            }
            Register(settings, path, "timeline/horizen-sample");
            Register(settings, "Assets/Horizen/Samples/Stage9Idle.anim", "animation/horizen-sample-idle");
        }
        private static void Register(AddressableAssetSettings settings, string path, string address)
        {
            var guid = AssetDatabase.AssetPathToGUID(path);
            if (string.IsNullOrEmpty(guid)) throw new System.InvalidOperationException("Missing sample asset: " + path);
            if (settings.groups.Where(group => group != null).SelectMany(group => group.entries).Any(entry => entry.address == address && entry.guid != guid))
                throw new System.InvalidOperationException("Conflicting sample address: " + address);
            var entry = settings.FindAssetEntry(guid) ?? settings.CreateOrMoveEntry(guid, settings.DefaultGroup);
            entry.SetAddress(address, true);
            EditorUtility.SetDirty(entry.parentGroup);
        }
    }
}
