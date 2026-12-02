using System;
using System.Linq;
using Horizen.Characters.Control;
using Horizen.Networking;
using Horizen.Networking.Characters;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Character.Abilities;
using Opsive.UltimateCharacterController.Utility.Builders;
using UnityEditor;
using UnityEngine;

namespace Horizen.Editor
{
    /// <summary>Explicitly extends a copied, authored network character prefab with the Stage 12 contract.</summary>
    internal static class NetworkCharacterSetup
    {
        [MenuItem("Horizen/Networking/Prepare Selected Character Replication")]
        private static void Prepare()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Exit Play Mode first.");
            var prefab = Selection.activeObject as GameObject;
            var path = prefab == null ? "" : AssetDatabase.GetAssetPath(prefab);
            if (prefab == null || !path.StartsWith("Assets/Horizen/", StringComparison.Ordinal) || PrefabUtility.GetPrefabAssetType(prefab) != PrefabAssetType.Regular)
                throw new InvalidOperationException("Select a regular, copied network character prefab under Assets/Horizen.");
            NetworkPrefabValidation.Validate(prefab);
            if (prefab.GetComponent<UltimateCharacterLocomotion>() == null) throw new InvalidOperationException("The prefab must already contain UCC and the native NGO monitors.");
            if (!EditorUtility.DisplayDialog("Prepare network character", "Append CharacterReplication to this prefab? If it is an AI character, also append a manual scripted movement ability. Rebuild Addressables on every peer afterwards.", "Prepare", "Cancel")) return;
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var native = root.GetComponent<UltimateCharacterLocomotion>();
                if (root.GetComponent<CharacterReplication>() == null) root.AddComponent<CharacterReplication>();
                if (root.GetComponent<UltimateCharacterLocomotionHandler>() == null && !(native.Abilities ?? Array.Empty<Ability>()).Any(a => a is ScriptMovementAbility))
                {
                    var ability = AbilityBuilder.AddAbility(native, typeof(ScriptMovementAbility));
                    if (ability == null) throw new InvalidOperationException("Native builder could not add scripted movement.");
                    ability.StartType = Ability.AbilityStartType.Manual;
                    ability.StopType = Ability.AbilityStopType.Manual;
                    EditorUtility.SetDirty(native);
                }
                if (PrefabUtility.SaveAsPrefabAsset(root, path) == null) throw new InvalidOperationException("Could not save the network prefab.");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            NetworkPrefabValidation.Validate(AssetDatabase.LoadAssetAtPath<GameObject>(path));
            Debug.Log("Horizen Stage 12 character prepared. Register its Addressable address and rebuild identical content for every peer.");
        }
    }
}
