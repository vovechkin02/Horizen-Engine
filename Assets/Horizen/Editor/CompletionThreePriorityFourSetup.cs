using System;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Horizen.Editor
{
    /// <summary>Creates small renderer-only body, equipment and attachment assets for remote reconstruction tests.</summary>
    internal static class CompletionThreePriorityFourSetup
    {
        internal static void Setup(AddressableAssetSettings settings)
        {
            Prefab(settings, "CompletionThreeRemoteBody", "prefabs/completion-three-remote-body", root =>
            {
                Mesh(root.transform, "BodyMesh", PrimitiveType.Capsule, Vector3.up, Vector3.one);
                var mount = new GameObject("Hand");
                mount.transform.SetParent(root.transform, false);
                mount.transform.localPosition = new Vector3(0.55f, 1.1f, 0.2f);
            });
            Prefab(settings, "CompletionThreeRemoteItem", "prefabs/completion-three-remote-item", root =>
            {
                Mesh(root.transform, "ItemMesh", PrimitiveType.Cube, Vector3.forward * 0.2f, new Vector3(0.15f, 0.15f, 0.6f));
                var mount = new GameObject("Mount");
                mount.transform.SetParent(root.transform, false);
                mount.transform.localPosition = Vector3.up * 0.13f;
            });
            Prefab(settings, "CompletionThreeRemoteAttachment", "prefabs/completion-three-remote-attachment", root =>
                Mesh(root.transform, "AttachmentMesh", PrimitiveType.Cube, Vector3.zero, Vector3.one * 0.1f));
            const string materialPath = "Assets/Horizen/Samples/CompletionThreeRemoteMaterial.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                if (shader == null) throw new InvalidOperationException("No sample fixture shader available.");
                material = new Material(shader) { name = "CompletionThreeRemoteMaterial" };
                AssetDatabase.CreateAsset(material, materialPath);
            }
            Register(settings, materialPath, "materials/completion-three-remote");
        }

        private static void Mesh(Transform parent, string name, PrimitiveType primitive, Vector3 position, Vector3 scale)
        {
            var mesh = GameObject.CreatePrimitive(primitive);
            Object.DestroyImmediate(mesh.GetComponent<Collider>());
            mesh.name = name;
            mesh.transform.SetParent(parent, false);
            mesh.transform.localPosition = position;
            mesh.transform.localScale = scale;
        }

        private static void Prefab(AddressableAssetSettings settings, string name, string address, Action<GameObject> initialize)
        {
            var path = "Assets/Horizen/Samples/Prefabs/" + name + ".prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
            {
                var root = new GameObject(name);
                try
                {
                    initialize(root);
                    if (PrefabUtility.SaveAsPrefabAsset(root, path) == null) throw new InvalidOperationException("Failed to save remote visual fixture.");
                }
                finally { Object.DestroyImmediate(root); }
            }
            Register(settings, path, address);
        }

        private static void Register(AddressableAssetSettings settings, string path, string address)
        {
            var guid = AssetDatabase.AssetPathToGUID(path);
            if (settings.groups.Where(group => group != null).SelectMany(group => group.entries).Any(entry => entry.address == address && entry.guid != guid))
                throw new InvalidOperationException("Conflicting visual fixture address: " + address);
            var entry = settings.FindAssetEntry(guid) ?? settings.CreateOrMoveEntry(guid, settings.DefaultGroup);
            entry.SetAddress(address, true);
            EditorUtility.SetDirty(entry.parentGroup);
        }
    }
}
