using System;
using System.IO;
using System.Text;
using Horizen.Characters;
using Opsive.UltimateCharacterController.Character;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEngine;

namespace Horizen.Editor
{
    /// <summary>Exports a reusable Lua recipe for an authored template or an explicitly registered character prefab.</summary>
    internal static class CharacterRecipeExporter
    {
        [MenuItem("Horizen/Characters/Export Selected Character Recipe")]
        private static void Export()
        {
            var asset = Selection.activeObject;
            var path = AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrEmpty(path)) throw new InvalidOperationException("Select a CharacterTemplate or character prefab asset.");
            string body;
            if (asset is CharacterTemplate template)
            {
                var definition = template.CopyDefinition();
                definition.id = null;
                definition.Validate();
                var json = JsonUtility.ToJson(definition);
                if (Encoding.UTF8.GetByteCount(json) > 65536) throw new InvalidOperationException("Definition exceeds the portable recipe limit.");
                body = "definition = " + Quote(json);
            }
            else if (asset is GameObject prefab && PrefabUtility.IsPartOfPrefabAsset(prefab) && prefab.GetComponent<UltimateCharacterLocomotion>() != null)
            {
                if (prefab.GetComponentInChildren<Unity.Netcode.NetworkObject>(true) != null || prefab.GetComponentInChildren<Opsive.Shared.Networking.INetworkInfo>(true) != null)
                    throw new InvalidOperationException("Network prefabs require the network reconstruction stage.");
                var settings = AddressableAssetSettingsDefaultObject.Settings;
                var entry = settings?.FindAssetEntry(AssetDatabase.AssetPathToGUID(path));
                if (entry == null || string.IsNullOrWhiteSpace(entry.address)) throw new InvalidOperationException("Register the complete prefab as an Addressable first.");
                body = "prefab = " + Quote(entry.address);
            }
            else throw new InvalidOperationException("Select a complete UCC character prefab or CharacterTemplate.");
            var output = EditorUtility.SaveFilePanel("Export character recipe", "", asset.name + "Recipe", "lua");
            if (string.IsNullOrEmpty(output)) return;
            File.WriteAllText(output, "return {\n    schema = 1,\n    " + body + "\n}\n", new UTF8Encoding(false));
            AssetDatabase.Refresh();
        }

        /// <summary>Quotes Lua text without evaluating asset names or JSON as source.</summary>
        private static string Quote(string value)
        {
            var result = new StringBuilder("\"");
            foreach (var character in value)
            {
                if (character == '\\' || character == '"') result.Append('\\').Append(character);
                else if (character < 32 || character == 127) result.Append('\\').Append(((int)character).ToString("D3", System.Globalization.CultureInfo.InvariantCulture));
                else result.Append(character);
            }
            return result.Append('"').ToString();
        }
    }
}
