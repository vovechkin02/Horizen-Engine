using System;
using UnityEngine;
using Opsive.UltimateCharacterController.Traits;
using NativeAttribute = Opsive.UltimateCharacterController.Traits.Attribute;

namespace Horizen.Characters.Presentation
{
    /// <summary>Configures native attributes before the manager builds its name map in Awake.</summary>
    public sealed class CharacterAttributeConfiguration : CharacterAttributeManager
    {
        internal void Configure(CharacterAttributeDefinition[] definitions)
        {
            if (gameObject.activeInHierarchy) throw new InvalidOperationException("Configure attributes before activating the character.");
            var attributes = new NativeAttribute[definitions.Length];
            for (var i = 0; i < definitions.Length; i++)
                attributes[i] = new NativeAttribute(definitions[i].name, definitions[i].maximum);
            m_Attributes = attributes;
        }
    }

}
