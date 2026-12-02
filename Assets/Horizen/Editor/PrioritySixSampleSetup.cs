using System;
using System.Linq;
using Horizen.Gameplay.Behaviors.Graphs;
using Unity.Behavior;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Horizen.Editor
{
    /// <summary>Creates small native runtime assets used to qualify dynamic subgraphs and event channels.</summary>
    internal static class PrioritySixSampleSetup
    {
        internal static void Setup(AddressableAssetSettings settings)
        {
            const string folder = "Assets/Horizen/Samples/Behavior";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/Horizen/Samples", "Behavior");
            Register<BehaviorGraph>(settings, folder + "/Slow.asset", "behavior/priority6-slow", () => BehaviorGraphSampleFactory.Create("Priority 6 slow graph", 120, 11));
            Register<BehaviorGraph>(settings, folder + "/Fast.asset", "behavior/priority6-fast", () => BehaviorGraphSampleFactory.Create("Priority 6 fast graph", 1, 22));
            Register<HorizenTextChannel>(settings, folder + "/TextChannel.asset", "behavior/priority6-channel", ScriptableObject.CreateInstance<HorizenTextChannel>);
        }

        private static void Register<T>(AddressableAssetSettings settings, string path, string address, Func<T> create) where T : Object
        {
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing == null) AssetDatabase.CreateAsset(create(), path);
            else if (existing is not T) throw new InvalidOperationException("Unexpected existing qualification asset: " + path);
            if (AssetDatabase.LoadMainAssetAtPath(path) is BehaviorGraph graph)
            {
                var blackboard = BehaviorGraphSampleFactory.CreateSourceBlackboard(graph);
                if (blackboard != null)
                {
                    AssetDatabase.AddObjectToAsset(blackboard, graph);
                    EditorUtility.SetDirty(graph);
                }
            }
            var guid = AssetDatabase.AssetPathToGUID(path);
            if (settings.groups.Where(group => group != null).SelectMany(group => group.entries).Any(entry => entry.address == address && entry.guid != guid)) throw new InvalidOperationException("Conflicting behavior address: " + address);
            var registration = settings.FindAssetEntry(guid) ?? settings.CreateOrMoveEntry(guid, settings.DefaultGroup);
            registration.SetAddress(address, true);
            EditorUtility.SetDirty(registration.parentGroup);
        }
    }
}
