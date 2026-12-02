using System;
using System.Collections.Generic;
using System.Linq;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Character.Abilities;
using Opsive.UltimateCharacterController.Game;
using Opsive.UltimateCharacterController.Utility.Builders;
using UnityEngine;

namespace Horizen.Characters.Construction
{
    /// <summary>Builds jointed ragdoll bodies before the native Ragdoll ability caches them.</summary>
    public static class CharacterRagdollBuilder
    {
        private sealed class Bone
        {
            internal Transform Transform;
            internal Transform Parent;
            internal Vector3 Center;
            internal Vector3 Axis;
            internal float Height;
            internal float Radius;
            internal float Weight;
        }

        /// <summary>Validates the complete skeleton before adding bodies, joints or the native ability.</summary>
        public static void Build(UltimateCharacterLocomotion locomotion, GameObject model, CharacterRagdollDefinition definition, PhysicsMaterial material)
        {
            if (locomotion == null || model == null || definition == null) throw new ArgumentException("Ragdoll requires an initialized character and one model.");
            definition.Validate();
            if (locomotion.GetAbility<Ragdoll>() != null) throw new InvalidOperationException("A native ragdoll is already installed.");
            var root = locomotion.gameObject;
            if (root.GetComponent<Rigidbody>() == null) throw new InvalidOperationException("Missing native root rigidbody.");
            if (root.GetComponentsInChildren<Rigidbody>(true).Any(body => body.gameObject != root))
                throw new InvalidOperationException("Ragdoll assembly requires a clean model without existing child rigidbodies.");
            var bones = definition.bones.Length == 0 ? Humanoid(model, definition.radiusScale) : Explicit(model, definition.bones);
            var map = new Dictionary<Transform, Bone>();
            foreach (var bone in bones)
            {
                if (bone.Transform == null || !bone.Transform.gameObject.activeInHierarchy || !map.TryAdd(bone.Transform, bone)) throw new ArgumentException("Duplicate or inactive ragdoll bone.");
                if (bone.Transform.GetComponent<Collider>() != null || bone.Transform.GetComponent<Joint>() != null) throw new ArgumentException("A ragdoll bone already has a collider or joint: " + bone.Transform.name);
                var scale = bone.Transform.lossyScale;
                if (scale.x <= 0 || Mathf.Abs(scale.x - scale.y) > 0.001f || Mathf.Abs(scale.x - scale.z) > 0.001f) throw new ArgumentException("Ragdoll bones require positive uniform world scale.");
            }
            if (bones.Count(bone => bone.Parent == null) != 1) throw new ArgumentException("Ragdoll requires one root body.");
            foreach (var bone in bones)
                if (bone.Parent != null && (!map.ContainsKey(bone.Parent) || bone.Parent == bone.Transform || !bone.Transform.IsChildOf(bone.Parent))) throw new ArgumentException("Each ragdoll parent must be an ancestor body.");
            var sum = bones.Sum(bone => bone.Weight);
            var bodies = new Dictionary<Transform, Rigidbody>();
            foreach (var bone in bones)
            {
                var target = bone.Transform.gameObject;
                target.layer = LayerManager.SubCharacter;
                var body = target.AddComponent<Rigidbody>();
                body.mass = definition.mass * bone.Weight / sum;
                body.isKinematic = true;
                body.useGravity = false;
                body.constraints = RigidbodyConstraints.FreezeAll;
                var collider = target.AddComponent<CapsuleCollider>();
                collider.direction = DominantAxis(bone.Axis);
                collider.center = bone.Center;
                collider.radius = bone.Radius;
                collider.height = Mathf.Max(bone.Height, bone.Radius * 2);
                if (material != null) collider.sharedMaterial = material;
                bodies.Add(bone.Transform, body);
            }
            foreach (var bone in bones)
            {
                if (bone.Parent == null) continue;
                var joint = bone.Transform.gameObject.AddComponent<CharacterJoint>();
                joint.connectedBody = bodies[bone.Parent];
                joint.axis = bone.Axis.normalized;
                joint.swingAxis = Vector3.Cross(joint.axis, Mathf.Abs(Vector3.Dot(joint.axis, Vector3.up)) < 0.95f ? Vector3.up : Vector3.right).normalized;
                joint.enableCollision = false;
                joint.enablePreprocessing = false;
                joint.lowTwistLimit = new SoftJointLimit { limit = -definition.twistLimit };
                joint.highTwistLimit = new SoftJointLimit { limit = definition.twistLimit };
                joint.swing1Limit = new SoftJointLimit { limit = definition.swingLimit };
                joint.swing2Limit = new SoftJointLimit { limit = definition.swingLimit };
            }
            var ability = (Ragdoll)AbilityBuilder.AddAbility(locomotion, typeof(Ragdoll));
            ability.StartOnDeath = definition.startOnDeath;
            ability.StartDelay = 0;
        }

        private static int DominantAxis(Vector3 axis)
        {
            axis = new Vector3(Mathf.Abs(axis.x), Mathf.Abs(axis.y), Mathf.Abs(axis.z));
            return axis.x >= axis.y && axis.x >= axis.z ? 0 : axis.y >= axis.z ? 1 : 2;
        }

        private static Bone[] Explicit(GameObject model, CharacterRagdollBoneDefinition[] definitions)
        {
            Transform Find(string path) => path == "." ? model.transform : model.transform.Find(path);
            return definitions.Select(entry => new Bone
            {
                Transform = Find(entry.path), Parent = string.IsNullOrEmpty(entry.parent) ? null : Find(entry.parent) ?? throw new ArgumentException("Missing ragdoll parent: " + entry.parent),
                Center = entry.center, Axis = entry.direction == 0 ? Vector3.right : entry.direction == 1 ? Vector3.up : Vector3.forward,
                Height = entry.height, Radius = entry.radius, Weight = entry.weight
            }).ToArray();
        }

        private static Bone[] Humanoid(GameObject model, float radiusScale)
        {
            var animator = model.GetComponentInChildren<Animator>(true);
            if (animator == null || !animator.isHuman || animator.avatar == null || !animator.avatar.isValid)
                throw new ArgumentException("Automatic ragdoll generation requires a valid humanoid Avatar. Supply explicit bone paths for generic rigs.");
            Transform Get(HumanBodyBones bone) => animator.GetBoneTransform(bone) ?? throw new ArgumentException("Missing humanoid bone: " + bone);
            var definitions = new[]
            {
                (HumanBodyBones.Hips, HumanBodyBones.LastBone, HumanBodyBones.Spine, 3f),
                (HumanBodyBones.Spine, HumanBodyBones.Hips, HumanBodyBones.Head, 3f),
                (HumanBodyBones.Head, HumanBodyBones.Spine, HumanBodyBones.LastBone, 1f),
                (HumanBodyBones.LeftUpperArm, HumanBodyBones.Spine, HumanBodyBones.LeftLowerArm, 1f),
                (HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftHand, 0.7f),
                (HumanBodyBones.RightUpperArm, HumanBodyBones.Spine, HumanBodyBones.RightLowerArm, 1f),
                (HumanBodyBones.RightLowerArm, HumanBodyBones.RightUpperArm, HumanBodyBones.RightHand, 0.7f),
                (HumanBodyBones.LeftUpperLeg, HumanBodyBones.Hips, HumanBodyBones.LeftLowerLeg, 2f),
                (HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftFoot, 1.4f),
                (HumanBodyBones.RightUpperLeg, HumanBodyBones.Hips, HumanBodyBones.RightLowerLeg, 2f),
                (HumanBodyBones.RightLowerLeg, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightFoot, 1.4f)
            };
            var result = new List<Bone>();
            foreach (var (id, parent, end, weight) in definitions)
            {
                var transform = Get(id);
                var delta = end == HumanBodyBones.LastBone ? transform.InverseTransformVector((transform.position - Get(HumanBodyBones.Spine).position) * 0.25f) : transform.InverseTransformPoint(Get(end).position);
                var length = delta.magnitude;
                if (length < 0.001f) throw new ArgumentException("Degenerate humanoid bone: " + id);
                result.Add(new Bone { Transform = transform, Parent = parent == HumanBodyBones.LastBone ? null : Get(parent), Center = delta * 0.5f, Axis = delta, Height = length, Radius = Mathf.Max(0.005f, length * radiusScale), Weight = weight });
            }
            return result.ToArray();
        }
    }
}
