using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Horizen.Development;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Inventory;
using Opsive.UltimateCharacterController.Items;
using Opsive.UltimateCharacterController.Objects;
using Opsive.UltimateCharacterController.Objects.CharacterAssist;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Horizen.Editor
{
    /// <summary>Authors a reviewed subset of portable, character-local equipment recipes without modifying native assets.</summary>
    internal sealed class ItemRecipeWindow : EditorWindow
    {
        private enum ActionKind { None, Melee, Shootable, Magic, Shield }
        private ItemCollection collection;
        private ItemType ammunition;
        private GameObject model;
        private RuntimeAnimatorController animator;
        private Material invisibleMaterial;
        private string itemName = "Equipment", category = "", instanceId = "";
        private long definitionId = 7500;
        private int capacity = 1, slot, animatorItemId, clipSize = 12;
        private bool firstPerson = true;
        private ActionKind action;
        private float damage = 10, range = 20, radius = 0.5f, useRate = 0.2f, absorption = 1;
        private string preview = "", status = "";
        private Vector2 scroll;

        [MenuItem("Horizen/Characters/Item Recipe Designer")]
        private static void Open() => GetWindow<ItemRecipeWindow>("Item Recipe Designer");

        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.HelpBox("Creates portable generated-item recipes. The destination character must use the selected collection and provide compatible native slots and abilities. This window does not instantiate or modify a character.", MessageType.Info);
            collection = (ItemCollection)EditorGUILayout.ObjectField("Inventory collection", collection, typeof(ItemCollection), false);
            var categories = collection == null ? Array.Empty<string>() : (collection.Categories ?? Array.Empty<Category>()).Where(value => value != null).Select(value => value.name).Distinct().ToArray();
            if (categories.Length > 0)
            {
                var index = Math.Max(0, Array.IndexOf(categories, category));
                category = categories[EditorGUILayout.Popup("Category", index, categories)];
            }
            itemName = EditorGUILayout.TextField("Item name", itemName);
            definitionId = EditorGUILayout.LongField("Local definition ID", definitionId);
            capacity = EditorGUILayout.IntField("Definition capacity", capacity);
            instanceId = EditorGUILayout.TextField("Instance ID (optional)", instanceId);
            slot = EditorGUILayout.IntField("Native slot", slot);
            animatorItemId = EditorGUILayout.IntField("Animator item ID", animatorItemId);
            firstPerson = EditorGUILayout.Toggle("First-person model", firstPerson);
            model = (GameObject)EditorGUILayout.ObjectField("Visual model", model, typeof(GameObject), false);
            animator = (RuntimeAnimatorController)EditorGUILayout.ObjectField("Animator (optional)", animator, typeof(RuntimeAnimatorController), false);
            if (!firstPerson) invisibleMaterial = (Material)EditorGUILayout.ObjectField("Invisible material", invisibleMaterial, typeof(Material), false);
            action = (ActionKind)EditorGUILayout.EnumPopup("Native action", action);
            if (action != ActionKind.None)
            {
                useRate = EditorGUILayout.FloatField("Use interval", useRate);
                if (action == ActionKind.Shield) absorption = EditorGUILayout.FloatField("Absorption", absorption);
                else
                {
                    damage = EditorGUILayout.FloatField("Damage", damage);
                    if (action == ActionKind.Melee || action == ActionKind.Magic) radius = EditorGUILayout.FloatField("Radius", radius);
                    if (action == ActionKind.Shootable || action == ActionKind.Magic) range = EditorGUILayout.FloatField("Range", range);
                    if (action == ActionKind.Shootable)
                    {
                        ammunition = (ItemType)EditorGUILayout.ObjectField("Collection ammunition", ammunition, typeof(ItemType), false);
                        clipSize = EditorGUILayout.IntField("Clip size", clipSize);
                    }
                }
            }
            if (GUILayout.Button("Validate and preview Lua")) Execute(() => preview = Generate());
            if (GUILayout.Button("Export Lua recipe")) Execute(() =>
            {
                var generated = Generate();
                var path = EditorUtility.SaveFilePanel("Export item recipe", "", "item-recipe", "lua");
                if (string.IsNullOrEmpty(path)) return;
                File.WriteAllText(path, generated, new UTF8Encoding(false));
                preview = generated;
                AssetDatabase.Refresh();
            });
            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, MessageType.None);
            if (!string.IsNullOrEmpty(preview)) EditorGUILayout.SelectableLabel(preview, EditorStyles.textArea, GUILayout.MinHeight(280));
            EditorGUILayout.EndScrollView();
        }

        private string Generate()
        {
            if (collection == null || !AssetDatabase.Contains(collection)) throw new InvalidOperationException("Select an authored inventory collection.");
            Address(collection);
            var categories = collection.Categories ?? Array.Empty<Category>();
            var items = collection.ItemTypes ?? Array.Empty<ItemType>();
            if (string.IsNullOrWhiteSpace(category) || categories.Count(value => value != null && value.name == category) != 1) throw new InvalidOperationException("Select an unambiguous collection category.");
            if (string.IsNullOrWhiteSpace(itemName) || itemName.Length > 128 || definitionId < 1 || definitionId > uint.MaxValue || items.Any(item => item != null && item.ID == definitionId) || capacity < 1 || capacity > 1000000 || slot < 0 || slot > 127 || animatorItemId < 0)
                throw new InvalidOperationException("Invalid local definition identity, capacity or slot.");
            if (instanceId.Length > 96 || instanceId.Any(c => !(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '.' || c == '_' || c == '-'))) throw new InvalidOperationException("Invalid physical item instance ID.");
            if (model == null && (action != ActionKind.None || animator != null)) throw new InvalidOperationException("An action or animator requires a model.");
            if (model != null && (!PrefabUtility.IsPartOfPrefabAsset(model) || model.GetComponentInChildren<CharacterItem>(true) != null || model.GetComponentInChildren<UltimateCharacterLocomotion>(true) != null || model.GetComponentInChildren<Unity.Netcode.NetworkObject>(true) != null || model.GetComponentInChildren<Opsive.Shared.Networking.INetworkInfo>(true) != null || model.GetComponentInChildren<ItemPickupBase>(true) != null || model.GetComponentInChildren<TrajectoryObject>(true) != null)) throw new InvalidOperationException("Select a visual-only prefab without character, item or network components.");
            if (!firstPerson && model != null && invisibleMaterial == null) throw new InvalidOperationException("Third-person items require the invisible material.");
            var options = new StringBuilder("    options = { definition = ").Append(definitionId.ToString(CultureInfo.InvariantCulture)).Append(", name = ").Append(Quote(itemName))
                .Append(", slot = ").Append(slot).Append(", animatorItemId = ").Append(animatorItemId).Append(", amount = 1, firstPerson = ").Append(firstPerson ? "true" : "false");
            if (instanceId.Length != 0) options.Append(", instanceId = ").Append(Quote(instanceId));
            if (model != null) options.Append(", model = ").Append(Quote(Address(model)));
            if (animator != null) options.Append(", animator = ").Append(Quote(Address(animator)));
            if (!firstPerson && invisibleMaterial != null) options.Append(", invisibleMaterial = ").Append(Quote(Address(invisibleMaterial)));
            var dependencies = new StringBuilder("    definitions = {\n        { id = ").Append(definitionId.ToString(CultureInfo.InvariantCulture)).Append(", name = ").Append(Quote(itemName)).Append(", capacity = ").Append(capacity).Append(", [\"local\"] = true, categories = {").Append(Quote(category)).Append("} }");
            if (action != ActionKind.None)
            {
                options.Append(", actions = {{ type = ").Append(Quote(action.ToString())).Append(", useRate = ").Append(Number(useRate, 0.01f, 3600));
                if (action == ActionKind.Shield) options.Append(", absorption = ").Append(Number(absorption, 0, 1));
                else
                {
                    options.Append(", damage = ").Append(Number(damage, 0, 1000000));
                    if (action == ActionKind.Melee || action == ActionKind.Magic) options.Append(", radius = ").Append(Number(radius, 0.01f, 100));
                    if (action == ActionKind.Shootable || action == ActionKind.Magic) options.Append(", range = ").Append(Number(range, 0.1f, 10000));
                    if (action == ActionKind.Shootable)
                    {
                        if (ammunition == null || !items.Contains(ammunition) || ammunition.ID == 0 || ammunition.Capacity < 1 || ammunition.Capacity > 1000000 || clipSize < 1 || clipSize > 1000) throw new InvalidOperationException("Select valid canonical ammunition from the collection and a valid clip size.");
                        var ammoCategories = ammunition.CategoryIDs?.Select(id => categories.Single(value => value != null && value.ID == id).name).ToArray() ?? Array.Empty<string>();
                        if (ammoCategories.Length > 32 || ammoCategories.Distinct().Count() != ammoCategories.Length) throw new InvalidOperationException("Invalid ammunition category roster.");
                        options.Append(", ammo = ").Append(ammunition.ID).Append(", clipSize = ").Append(clipSize).Append(", ammoDrop = \"Nothing\"");
                        dependencies.Append(",\n        { id = ").Append(ammunition.ID).Append(", name = ").Append(Quote(ammunition.name)).Append(", capacity = ").Append(ammunition.Capacity).Append(", [\"local\"] = false, categories = {").Append(string.Join(", ", ammoCategories.Select(Quote))).Append("} }");
                    }
                }
                options.Append("}}");
            }
            var result = "return {\n    schema = 1,\n" + options + " },\n" + dependencies + "\n    }\n}\n";
            ContentValidation.ValidateLua(result, "ItemRecipeDesigner");
            return result;
        }

        private static string Address(Object asset)
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            var path = AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrEmpty(path) || AssetDatabase.LoadMainAssetAtPath(path) != asset) throw new InvalidOperationException("Select a main project asset rather than a subasset: " + asset.name);
            var guid = AssetDatabase.AssetPathToGUID(path);
            var entry = settings?.FindAssetEntry(guid);
            if (entry == null || string.IsNullOrWhiteSpace(entry.address) || entry.address.Length > 256 || settings.groups.Where(group => group != null).SelectMany(group => group.entries).Count(value => value.address == entry.address) != 1)
                throw new InvalidOperationException("Register a unique explicit Addressable entry for " + asset.name + ".");
            return entry.address;
        }

        private static string Number(float value, float min, float max)
        {
            if (!(value >= min && value <= max)) throw new InvalidOperationException("Native action value outside its supported bounds.");
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string Quote(string value)
        {
            var result = new StringBuilder("\"");
            foreach (var character in value)
            {
                if (character == '\\' || character == '"') result.Append('\\').Append(character);
                else if (character < 32 || character == 127) result.Append('\\').Append(((int)character).ToString("D3", CultureInfo.InvariantCulture));
                else result.Append(character);
            }
            return result.Append('"').ToString();
        }

        private void Execute(Action action)
        {
            try { action(); status = "Recipe syntax and selected asset metadata validated. Native character validation is still required."; }
            catch (Exception error) { status = error.Message; preview = ""; }
        }
    }
}
