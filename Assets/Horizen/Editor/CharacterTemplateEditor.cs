using System;
using System.Linq;
using System.IO;
using System.Text;
using Horizen.Characters;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Horizen.Editor
{
    /// <summary>Authors and validates the same character definitions that Lua uses at runtime.</summary>
    [CustomEditor(typeof(CharacterTemplate))]
    public sealed class CharacterTemplateEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var template = (CharacterTemplate)target;
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                if (GUILayout.Button("Validate Definition")) Execute(() => Validate(template));
                if (GUILayout.Button("Create Scene Character")) Execute(() => Create(template));
                if (GUILayout.Button("Register Addressable Template")) Execute(() => Register(template));
                if (GUILayout.Button("Export Construction Definition JSON")) Execute(() => ExportDefinition(template));
                if (GUILayout.Button("Import Construction Definition JSON")) Execute(() => ImportDefinition(template));
            }
        }

        private static void Validate(CharacterTemplate template)
        {
            ValidateDefinition(template.CopyDefinition());
            Debug.Log("Horizen character definition and Addressable addresses validated.", template);
        }

        private static void ValidateDefinition(CharacterDefinition d)
        {
            d.Validate();
            CharacterAssembler.ValidatePerspective(d);
            foreach (var model in d.ModelList()) { Resolve(model.model, "prefab"); Resolve(model.animator, "animatorController"); }
            foreach (var arm in d.arms) { Resolve(arm.model, "prefab"); Resolve(arm.animator, "animatorController"); }
            Resolve(d.input, "inputActions"); Resolve(d.colliderMaterial, "physicsMaterial"); Resolve(d.invisibleMaterial, "material");
            Resolve(d.itemCollection, "itemCollection"); Resolve(d.itemSetRule, "itemSetRule");
            Resolve(d.movingPreset, "statePreset"); Resolve(d.moveTowardsPreset, "statePreset");
        }

        private static void ExportDefinition(CharacterTemplate template)
        {
            var definition = template.CopyDefinition();
            ValidateDefinition(definition);
            var path = EditorUtility.SaveFilePanel("Export character definition", "", template.name, "json");
            if (!string.IsNullOrEmpty(path)) File.WriteAllText(path, JsonUtility.ToJson(definition, true), new UTF8Encoding(false));
        }

        private static void ImportDefinition(CharacterTemplate template)
        {
            var path = EditorUtility.OpenFilePanel("Import character definition", "", "json");
            if (string.IsNullOrEmpty(path)) return;
            if (new FileInfo(path).Length > 65536) throw new InvalidOperationException("Definition exceeds portable size limit.");
            var definition = JsonUtility.FromJson<CharacterDefinition>(File.ReadAllText(path)) ?? throw new ArgumentException("Invalid construction definition.");
            ValidateDefinition(definition);
            Undo.RecordObject(template, "Import Horizen Character Definition");
            template.definition = definition;
            EditorUtility.SetDirty(template);
        }

        private static void Create(CharacterTemplate template)
        {
            Validate(template);
            var definition = template.CopyDefinition();
            var root = new GameObject(definition.name);
            try
            {
                CharacterAssembler.Build(root, definition, Resolve);
                Undo.RegisterCreatedObjectUndo(root, "Create Horizen Character");
                Selection.activeGameObject = root;
            }
            catch { DestroyImmediate(root); throw; }
        }

        private static Object Resolve(string address, string type)
        {
            if (string.IsNullOrEmpty(address)) return null;
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null) throw new InvalidOperationException("Create Addressables settings first.");
            var matches = settings.groups.Where(group => group != null).SelectMany(group => group.entries)
                .Where(entry => entry.address == address).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException("Expected exactly one explicit Addressable entry: " + address);
            var expected = type switch
            {
                "prefab" => typeof(GameObject), "animatorController" => typeof(RuntimeAnimatorController),
                "inputActions" => typeof(UnityEngine.InputSystem.InputActionAsset), "physicsMaterial" => typeof(PhysicsMaterial),
                "material" => typeof(Material), "itemCollection" => typeof(Opsive.UltimateCharacterController.Inventory.ItemCollection),
                "itemSetRule" => typeof(Opsive.UltimateCharacterController.Inventory.ItemSetRuleBase),
                "statePreset" => typeof(Opsive.Shared.StateSystem.PersistablePreset), _ => throw new ArgumentException(type)
            };
            var value = AssetDatabase.LoadAssetAtPath(matches[0].AssetPath, expected);
            if (value == null) throw new InvalidOperationException("Incorrect asset type: " + address);
            return value;
        }

        private static void Register(CharacterTemplate template)
        {
            var settings = AddressableAssetSettingsDefaultObject.GetSettings(true);
            var guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(template));
            var address = "characters/templates/" + template.name;
            if (settings.groups.Where(group => group != null).SelectMany(group => group.entries).Any(entry => entry.address == address && entry.guid != guid))
                throw new InvalidOperationException("Address already in use: " + address);
            var entry = settings.FindAssetEntry(guid) ?? settings.CreateOrMoveEntry(guid, settings.DefaultGroup);
            entry.SetAddress(address, true);
            EditorUtility.SetDirty(entry.parentGroup);
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
        }

        private static void Execute(Action action)
        {
            try { action(); }
            catch (Exception exception) { Debug.LogException(exception); }
        }
    }
}
