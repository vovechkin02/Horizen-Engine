using System;
using System.Collections.Generic;
using UnityEngine;

namespace Horizen.Characters.Construction
{
    /// <summary>Portable ragdoll authoring data. Empty bones selects humanoid auto-generation.</summary>
    [Serializable]
    public sealed class CharacterRagdollDefinition
    {
        public float mass = 70;
        public float radiusScale = 0.18f;
        public float twistLimit = 25;
        public float swingLimit = 45;
        public bool startOnDeath = true;
        public CharacterRagdollBoneDefinition[] bones = Array.Empty<CharacterRagdollBoneDefinition>();

        public void Validate()
        {
            if (!InRange(mass, 1, 1000) || !InRange(radiusScale, 0.05f, 0.45f) || !InRange(twistLimit, 0, 90) || !InRange(swingLimit, 0, 90) || bones == null || bones.Length > 64 || bones.Length == 1)
                throw new ArgumentException("Invalid ragdoll configuration.");
            var paths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var bone in bones)
                if (bone == null || string.IsNullOrWhiteSpace(bone.path) || bone.path.Length > 512 || !paths.Add(bone.path) || bone.direction < 0 || bone.direction > 2 || !InRange(bone.radius, 0.001f, 5) || !InRange(bone.height, bone.radius * 2, 10) || !InRange(bone.weight, 0.01f, 100) || !InRange(bone.center.x, -10, 10) || !InRange(bone.center.y, -10, 10) || !InRange(bone.center.z, -10, 10))
                    throw new ArgumentException("Invalid ragdoll bone definition.");
        }
        private static bool InRange(float value, float min, float max) => !float.IsNaN(value) && value >= min && value <= max;
    }

    [Serializable]
    public sealed class CharacterRagdollBoneDefinition
    {
        public string path;
        public string parent;
        public Vector3 center;
        public int direction = 1;
        public float height = 0.3f;
        public float radius = 0.08f;
        public float weight = 1;
    }
}
