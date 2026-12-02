using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Entities;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Horizen.Networking.Characters
{
    /// <summary>Creates only inert, validated local renderer hierarchies beneath an observed carrier.</summary>
    internal sealed class RecipeVisualInstance : IDisposable
    {
        internal GameObject Root { get; }
        internal Animator Animator { get; private set; }
        private bool disposed;
        private Transform bodyRoot;
        private readonly Dictionary<Transform, (Vector3 Position, Quaternion Rotation)> poseDefaults = new Dictionary<Transform, (Vector3, Quaternion)>();
        private bool animatorWasEnabled;

        internal RecipeVisualInstance(Transform parent, RecipeVisualFrame frame, Func<string, string, Object> resolve)
        {
            Root = new GameObject("Horizen Remote Presentation") { hideFlags = HideFlags.DontSave };
            Root.SetActive(false);
            Root.transform.SetParent(parent, false);
            Root.transform.localScale = frame.scale;
            try
            {
                var body = Build(frame.body, Root.transform, resolve);
                bodyRoot = body.transform;
                Animator = body.GetComponentInChildren<Animator>(true);
                animatorWasEnabled = Animator != null && Animator.enabled;
                foreach (var item in frame.equipment)
                {
                    var visual = Build(item.visual, item.visual.rootMount ? Root.transform : RecipeVisualFrame.FindMount(body.transform, item.visual.mount), resolve);
                    foreach (var attachment in item.attachments)
                        Build(attachment, RecipeVisualFrame.FindMount(visual.transform, attachment.mount), resolve);
                }
                if (!Root.GetComponentsInChildren<Renderer>(true).Any(renderer => renderer.enabled)) throw new InvalidOperationException("Presentation contains no enabled renderer.");
            }
            catch { Dispose(); throw; }
        }

        /// <summary>Reject scripts and physics before instantiation; additionally inspect the inactive clone's animator behaviours.</summary>
        internal static void ValidatePrefab(GameObject prefab)
        {
            if (prefab == null || prefab.scene.IsValid() || prefab.GetComponentsInChildren<Transform>(true).Length > 512)
                throw new ArgumentException("Expected a bounded authored visual prefab.");
            foreach (var component in prefab.GetComponentsInChildren<Component>(true))
                if (component == null || !(component is Transform || component is MeshFilter || component is MeshRenderer || component is SkinnedMeshRenderer || component is Animator || component is LODGroup))
                    throw new ArgumentException("Observer visual prefab contains an unsupported component: " + component?.GetType().Name);
            if (prefab.GetComponentsInChildren<Animator>(true).Length > 1) throw new ArgumentException("Each visual part supports one animator.");
        }

        private static GameObject Build(RecipeVisualFrame.Part part, Transform parent, Func<string, string, Object> resolve)
        {
            var prefab = resolve(part.address, "prefab") as GameObject;
            ValidatePrefab(prefab);
            var clone = Object.Instantiate(prefab, parent, false);
            clone.name = prefab.name;
            clone.transform.localPosition = part.position;
            clone.transform.localRotation = part.rotation;
            clone.transform.localScale = part.scale;
            var animator = clone.GetComponentInChildren<Animator>(true);
            if (!string.IsNullOrEmpty(part.controller))
            {
                animator ??= clone.AddComponent<Animator>();
                animator.runtimeAnimatorController = resolve(part.controller, "animatorController") as RuntimeAnimatorController ?? throw new ArgumentException("Missing visual animator controller.");
            }
            if (animator != null)
            {
                if ((animator.GetBehaviours<StateMachineBehaviour>()?.Length ?? 0) != 0) throw new ArgumentException("Remote presentation cannot execute animator state-machine behaviours.");
                animator.applyRootMotion = false;
                animator.fireEvents = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }
            clone.SetActive(true);
            return clone;
        }

        /// <summary>Applies bounded native bone samples without instantiating a physics ragdoll on observers.</summary>
        internal bool ApplyFrame(RecipeAnimatorFrame frame, string digest, bool initial)
        {
            if (frame == null || frame.visualDigest != digest || frame.bones == null || frame.bones.Length > 24) return false;
            if (frame.bones.Length != 0)
            {
                var changes = new Dictionary<Transform, RecipeAnimatorFrame.Bone>();
                foreach (var bone in frame.bones)
                {
                    if (string.IsNullOrEmpty(bone.path) || bone.path.Length > 512 || !Finite(bone.position.sqrMagnitude) || bone.position.sqrMagnitude > 1000000 || !Finite(Quaternion.Dot(bone.rotation, bone.rotation)) || Mathf.Abs(Quaternion.Dot(bone.rotation, bone.rotation) - 1) > 0.01f)
                        return false;
                    var transform = RecipeVisualFrame.FindMount(bodyRoot, bone.path);
                    if (!changes.TryAdd(transform, bone)) return false;
                }
                if (Animator != null) Animator.enabled = false;
                foreach (var pair in changes)
                {
                    if (!poseDefaults.ContainsKey(pair.Key)) poseDefaults.Add(pair.Key, (pair.Key.localPosition, pair.Key.localRotation));
                    pair.Key.SetLocalPositionAndRotation(pair.Value.position, pair.Value.rotation);
                }
                return true;
            }
            if (poseDefaults.Count != 0)
            {
                foreach (var pair in poseDefaults) if (pair.Key != null) pair.Key.SetLocalPositionAndRotation(pair.Value.Position, pair.Value.Rotation);
                poseDefaults.Clear();
                if (Animator != null) Animator.enabled = animatorWasEnabled;
                initial = true;
            }
            if (Animator != null && animatorWasEnabled)
            {
                if (!Animator.isInitialized) return false;
                frame.Apply(Animator, digest, initial);
            }
            return true;
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        internal void SetVisible(bool visible)
        {
            if (!disposed && Root != null && Root.activeSelf != visible) Root.SetActive(visible);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (Root != null)
            {
                Root.SetActive(false);
                EntityService.DestroyObject(Root);
            }
        }
    }
}
