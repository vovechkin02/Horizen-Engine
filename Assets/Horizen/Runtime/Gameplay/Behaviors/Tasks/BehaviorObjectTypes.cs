using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Horizen.Gameplay.Behaviors.Tasks
{
    /// <summary>Allowlisted native scene-component references; no arbitrary types or CLR userdata.</summary>
    internal static class BehaviorObjectTypes
    {
        private static readonly Dictionary<string, Type> Components = new Dictionary<string, Type>(StringComparer.Ordinal)
        {
            ["transform"] = typeof(Transform), ["boxCollider"] = typeof(BoxCollider), ["sphereCollider"] = typeof(SphereCollider),
            ["capsuleCollider"] = typeof(CapsuleCollider), ["rigidbody"] = typeof(Rigidbody), ["rigidbody2D"] = typeof(Rigidbody2D),
            ["light"] = typeof(Light), ["camera"] = typeof(Camera), ["audioSource"] = typeof(AudioSource),
            ["animator"] = typeof(Animator), ["meshRenderer"] = typeof(MeshRenderer), ["meshFilter"] = typeof(MeshFilter),
            ["particleSystem"] = typeof(ParticleSystem), ["characterController"] = typeof(CharacterController),
            ["navMeshAgent"] = typeof(UnityEngine.AI.NavMeshAgent), ["animation"] = typeof(UnityEngine.Animation)
        };
        internal static Type TypeFor(string name) => Components.TryGetValue(name, out var type) ? type : throw new ArgumentException("Unsupported component: " + name);
        internal static Component Resolve(GameObject entity, string name)
        {
            var matches = entity.GetComponents(TypeFor(name));
            return matches.Length == 1 ? matches[0] : null;
        }
        internal static string Name(Component component) => Components.FirstOrDefault(pair => pair.Value == component.GetType()).Key;
    }
}
