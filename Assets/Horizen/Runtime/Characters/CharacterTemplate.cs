using UnityEngine;

namespace Horizen.Characters
{
    /// <summary>Addressable editor-authored character definition consumed by the runtime factory.</summary>
    [CreateAssetMenu(menuName = "Horizen/Character Template", fileName = "CharacterTemplate")]
    public sealed class CharacterTemplate : ScriptableObject
    {
        public CharacterDefinition definition = new CharacterDefinition();

        /// <summary>Returns an independent copy, leaving the shared template asset unchanged.</summary>
        public CharacterDefinition CopyDefinition()
        {
            if (definition == null) throw new System.InvalidOperationException("Template has no definition.");
            return JsonUtility.FromJson<CharacterDefinition>(JsonUtility.ToJson(definition));
        }
    }
}
