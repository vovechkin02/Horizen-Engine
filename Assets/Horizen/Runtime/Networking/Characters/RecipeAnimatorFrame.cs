using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Horizen.Networking.Characters
{
    /// <summary>Sampled visual animator state, deliberately excluding triggers and arbitrary behaviour code.</summary>
    [Serializable]
    internal sealed class RecipeAnimatorFrame
    {
        public string visualDigest;
        public Bone[] bones = Array.Empty<Bone>();
        [Serializable] internal struct Bone { public string path; public Vector3 position; public Quaternion rotation; }
        public Parameter[] parameters = Array.Empty<Parameter>();
        public Layer[] layers = Array.Empty<Layer>();
        [Serializable] internal struct Parameter { public int hash, type; public float number; public int integer; public bool flag; }
        [Serializable] internal struct Layer { public int hash; public float time, weight; }

        internal static RecipeAnimatorFrame Capture(Animator animator, string digest, Transform model = null, bool ragdoll = false)
        {
            var frame = new RecipeAnimatorFrame { visualDigest = digest };
            if (ragdoll && model != null)
            {
                var bodies = model.GetComponentsInChildren<Rigidbody>(true);
                if (bodies.Length == 0 || bodies.Length > 24) return frame;
                try
                {
                    frame.bones = bodies.Select(body => new Bone { path = RecipeVisualFrame.RelativePath(model, body.transform), position = body.transform.localPosition, rotation = body.transform.localRotation.normalized }).ToArray();
                }
                catch (InvalidOperationException) { frame.bones = Array.Empty<Bone>(); }
                return frame;
            }
            if (animator == null || !animator.isActiveAndEnabled || !animator.isInitialized || animator.runtimeAnimatorController == null) return frame;
            var parameters = new List<Parameter>();
            foreach (var p in animator.parameters)
            {
                if (parameters.Count == 32) break;
                var entry = new Parameter { hash = p.nameHash, type = (int)p.type };
                switch (p.type)
                {
                    case AnimatorControllerParameterType.Float: entry.number = animator.GetFloat(p.nameHash); if (!Finite(entry.number)) continue; break;
                    case AnimatorControllerParameterType.Int: entry.integer = animator.GetInteger(p.nameHash); break;
                    case AnimatorControllerParameterType.Bool: entry.flag = animator.GetBool(p.nameHash); break;
                    default: continue;
                }
                parameters.Add(entry);
            }
            var layers = new Layer[Math.Min(8, animator.layerCount)];
            for (var i = 0; i < layers.Length; i++)
            {
                var info = animator.GetCurrentAnimatorStateInfo(i);
                layers[i] = new Layer { hash = info.fullPathHash, time = Finite(info.normalizedTime) ? Mathf.Clamp(info.normalizedTime, -100000, 100000) : 0, weight = animator.GetLayerWeight(i) };
            }
            frame.parameters = parameters.ToArray(); frame.layers = layers;
            return frame;
        }

        internal void Apply(Animator animator, string expectedDigest, bool initial)
        {
            if (visualDigest != expectedDigest || animator == null || !animator.isInitialized || parameters == null || parameters.Length > 32 || layers == null || layers.Length > 8) return;
            var roster = animator.parameters.ToDictionary(p => p.nameHash, p => p.type);
            foreach (var parameter in parameters)
            {
                if (!roster.TryGetValue(parameter.hash, out var type) || (int)type != parameter.type) continue;
                switch (type)
                {
                    case AnimatorControllerParameterType.Float: if (Finite(parameter.number)) animator.SetFloat(parameter.hash, parameter.number); break;
                    case AnimatorControllerParameterType.Int: animator.SetInteger(parameter.hash, parameter.integer); break;
                    case AnimatorControllerParameterType.Bool: animator.SetBool(parameter.hash, parameter.flag); break;
                }
            }
            for (var i = 0; i < Math.Min(layers.Length, animator.layerCount); i++)
            {
                var layer = layers[i];
                if (i > 0 && Finite(layer.weight)) animator.SetLayerWeight(i, Mathf.Clamp01(layer.weight));
                if (layer.hash == 0 || !Finite(layer.time) || !animator.HasState(i, layer.hash)) continue;
                var local = animator.GetCurrentAnimatorStateInfo(i);
                if (initial || local.fullPathHash != layer.hash || Mathf.Abs(local.normalizedTime - layer.time) > 0.5f)
                    animator.Play(layer.hash, i, layer.time);
            }
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
