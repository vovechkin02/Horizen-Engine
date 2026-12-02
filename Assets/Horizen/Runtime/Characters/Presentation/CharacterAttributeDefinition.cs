using System;

namespace Horizen.Characters.Presentation
{
    /// <summary>Serializable initial native attribute definition; values start at maximum.</summary>
    [Serializable]
    public sealed class CharacterAttributeDefinition
    {
        public string name;
        public float maximum = 100;
    }
}
