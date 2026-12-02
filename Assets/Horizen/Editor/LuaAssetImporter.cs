using System.IO;
using System.Text;
using UnityEditor.AssetImporters;
using UnityEngine;

namespace Horizen.Editor
{
    /// <summary>Imports UTF-8 Lua source as an Addressables-compatible TextAsset.</summary>
    [ScriptedImporter(1, "lua")]
    public sealed class LuaAssetImporter : ScriptedImporter
    {
        public override void OnImportAsset(AssetImportContext context)
        {
            var source = File.ReadAllText(context.assetPath, new UTF8Encoding(false, true));
            var asset = new TextAsset(source)
            {
                name = Path.GetFileNameWithoutExtension(context.assetPath)
            };
            context.AddObjectToAsset("source", asset);
            context.SetMainObject(asset);
        }
    }
}
