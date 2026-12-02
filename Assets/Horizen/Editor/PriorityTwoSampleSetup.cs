using System;
using System.Linq;
using Opsive.UltimateCharacterController.Items;
using Opsive.UltimateCharacterController.Objects;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;

namespace Horizen.Editor
{
    /// <summary>Registers minimal native construction fixtures; no vendor sample assets are changed.</summary>
    internal static class PriorityTwoSampleSetup
    {
        private const string Directory = "Assets/Horizen/Samples/Prefabs/";

        internal static void Setup(AddressableAssetSettings settings)
        {
            Register(settings, "PriorityTwoArms", "prefabs/priority-two-arms", root =>
            {
                var hand = new GameObject("Hand"); hand.transform.SetParent(root.transform, false);
                hand.AddComponent<CharacterItemSlot>().ID = 0;
            });
            Register(settings, "CompletionThreeDualSlotArms", "prefabs/completion-three-dual-slot-arms", root =>
            {
                for (var i = 0; i < 2; i++)
                {
                    var hand = new GameObject("Hand" + i);
                    hand.transform.SetParent(root.transform, false);
                    hand.transform.localPosition = Vector3.right * (i == 0 ? -0.25f : 0.25f);
                    hand.AddComponent<CharacterItemSlot>().ID = i;
                }
            });
            Register(settings, "PriorityTwoItem", "prefabs/priority-two-item", root =>
            {
                var point = new GameObject("FirePoint"); point.transform.SetParent(root.transform, false);
                point.transform.localPosition = Vector3.forward * 0.5f;
            });
            Register(settings, "CompletionTwoMeleeHitbox", "prefabs/completion-two-melee-hitbox", root =>
            {
                var point = new GameObject("Blade"); point.transform.SetParent(root.transform, false);
                point.transform.localPosition = Vector3.forward * 0.5f;
                point.AddComponent<BoxCollider>().size = new Vector3(0.1f, 0.1f, 1f);
            });
            Register(settings, "PriorityTwoProjectile", "prefabs/priority-two-projectile", root =>
            {
                root.AddComponent<SphereCollider>().radius = 0.05f;
                root.AddComponent<Projectile>().Lifespan = 3;
            });
        }

        private static void Register(AddressableAssetSettings settings, string name, string address, Action<GameObject> initialize)
        {
            var path = Directory + name + ".prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                var root = new GameObject(name);
                try
                {
                    initialize(root);
                    prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
                    if (prefab == null) throw new InvalidOperationException("Could not create fixture: " + path);
                }
                finally { UnityEngine.Object.DestroyImmediate(root); }
            }
            var guid = AssetDatabase.AssetPathToGUID(path);
            if (settings.groups.Where(group => group != null).SelectMany(group => group.entries).Any(entry => entry.address == address && entry.guid != guid))
                throw new InvalidOperationException("Conflicting sample address: " + address);
            var entry = settings.FindAssetEntry(guid) ?? settings.CreateOrMoveEntry(guid, settings.DefaultGroup);
            entry.SetAddress(address, true);
            EditorUtility.SetDirty(entry.parentGroup);
        }
    }
}
