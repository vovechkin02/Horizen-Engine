using System;
using UnityEngine;
using Horizen.Characters.Presentation;
using Horizen.Characters.Construction;
using System.Collections.Generic;

namespace Horizen.Characters
{
    /// <summary>Serializable construction contract shared by Lua and editor-authored templates.</summary>
    [Serializable]
    public sealed class CharacterDefinition
    {
        public string id;
        public string name = "Character";
        public string controller = "ai";
        public string perspective = "firstPerson";
        public string startingPerspective = "firstPerson";
        public string firstPersonMovementType = "firstPersonCombat";
        public string thirdPersonMovementType = "thirdPersonAdventure";
        public string model;
        public string animator;
        public string input;
        public string colliderMaterial;
        public string invisibleMaterial;
        public string movingPreset;
        public string moveTowardsPreset;
        public string itemCollection;
        public string itemSetRule;
        public bool active = true;
        public bool health = true;
        public string shieldAttribute;
        public CharacterAttributeDefinition[] attributes = Array.Empty<CharacterAttributeDefinition>();
        public bool standardAbilities = true;
        public bool inventory;
        public bool ik;
        public bool footEffects;
        public bool navigation;
        public bool firstPersonItems;
        public bool ragdoll;
        public CharacterRagdollDefinition ragdollSettings = new CharacterRagdollDefinition();
        public Vector3 position;
        public Quaternion rotation = Quaternion.identity;
        public CharacterModelDefinition[] models = Array.Empty<CharacterModelDefinition>();
        public CharacterSlotDefinition[] slots = Array.Empty<CharacterSlotDefinition>();
        public CharacterArmDefinition[] arms = Array.Empty<CharacterArmDefinition>();

        /// <summary>Checks structural requirements before any native construction.</summary>
        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 512 || (id != null && id.Length > 512))
                throw new ArgumentException("Invalid character name or id.");
            if (controller != "ai" && controller != "player" && controller != "lua")
                throw new ArgumentException("Controller must be ai, player or lua.");
            if (perspective != "firstPerson" && perspective != "thirdPerson" && perspective != "both")
                throw new ArgumentException("Invalid perspective.");
            if ((startingPerspective != "firstPerson" && startingPerspective != "thirdPerson") ||
                (perspective != "both" && startingPerspective != perspective))
                throw new ArgumentException("Starting perspective must be supported by the character.");
            if (controller == "player" && string.IsNullOrWhiteSpace(input))
                throw new ArgumentException("A player character requires an Input Action asset address.");
            if (inventory && (string.IsNullOrWhiteSpace(itemCollection) || string.IsNullOrWhiteSpace(itemSetRule)))
                throw new ArgumentException("Inventory requires an item collection and item set rule.");
            if (navigation && controller == "player") throw new ArgumentException("Navigation requires an AI or Lua controller.");
            if (firstPersonItems && (!inventory || perspective == "thirdPerson")) throw new ArgumentException("First-person items require inventory and first-person support.");
            if (attributes == null || attributes.Length > 64) throw new ArgumentException("Invalid attribute definitions.");
            var attributeNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in attributes)
                if (entry == null || string.IsNullOrWhiteSpace(entry.name) || entry.name.Length > 128 || !Finite(entry.maximum) || entry.maximum <= 0 || entry.maximum > 1000000 || !attributeNames.Add(entry.name))
                    throw new ArgumentException("Invalid or duplicate attribute definition.");
            if (health && attributes.Length != 0 && !attributeNames.Contains("Health")) throw new ArgumentException("Custom attributes must include Health when health is enabled.");
            if (!string.IsNullOrEmpty(shieldAttribute) && (!health || shieldAttribute == "Health" || !attributeNames.Contains(shieldAttribute))) throw new ArgumentException("Shield must reference a separate configured attribute.");
            if (models == null || slots == null || arms == null || models.Length > 16 || slots.Length > 128 || arms.Length > 16)
                throw new ArgumentException("Invalid model, arm or slot collection.");
            if (!string.IsNullOrEmpty(model) && models.Length != 0) throw new ArgumentException("Use either model or models, not both.");
            if (string.IsNullOrEmpty(model) && !string.IsNullOrEmpty(animator)) throw new ArgumentException("An animator address requires a model.");
            foreach (var entry in models)
                if (entry == null || string.IsNullOrWhiteSpace(entry.model)) throw new ArgumentException("Each model requires an address.");
            foreach (var entry in slots)
                if (entry == null || entry.id < 0 || entry.id > 127 || entry.path == null || !inventory)
                    throw new ArgumentException("Slots require inventory, a transform path and id 0–127.");
            foreach (var entry in arms)
                if (entry == null || string.IsNullOrWhiteSpace(entry.model) || entry.modelIndex < 0 || entry.modelIndex >= Math.Max(1, ModelList().Length) || perspective == "thirdPerson")
                    throw new ArgumentException("Invalid first-person arms definition.");
            if (ragdoll)
            {
                if (ModelList().Length != 1 || arms.Length != 0) throw new ArgumentException("Runtime ragdoll generation requires exactly one body model and no separate arms.");
                if (ragdollSettings == null) throw new ArgumentException("Missing ragdoll settings.");
                ragdollSettings.Validate();
            }
            if ((ik || footEffects) && ModelList().Length == 0) throw new ArgumentException("IK and foot effects require an animated model.");
            if (!Finite(position.x) || !Finite(position.y) || !Finite(position.z) || !Finite(Quaternion.Dot(rotation, rotation)) || Quaternion.Dot(rotation, rotation) < 0.000001f)
                throw new ArgumentException("Invalid character transform.");
        }

        public CharacterModelDefinition[] ModelList() => string.IsNullOrEmpty(model) ? models : new[] { new CharacterModelDefinition { model = model, animator = animator } };
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    [Serializable]
    public sealed class CharacterModelDefinition
    {
        public string model;
        public string animator;
    }

    [Serializable]
    public sealed class CharacterSlotDefinition
    {
        public string path = "";
        public int id;
    }

    [Serializable]
    public sealed class CharacterArmDefinition
    {
        public string model;
        public string animator;
        public int modelIndex;
    }
}
