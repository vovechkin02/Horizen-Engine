using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Inventory;
using Opsive.UltimateCharacterController.Traits;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Horizen.Networking.Characters
{
    /// <summary>Authored visual-only NGO carrier for a server-local UCC simulation. Never runs remote gameplay.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class NetworkRecipeProxy : NetworkBehaviour
    {
        private NetworkList<FixedString4096Bytes> chunks;
        private NetworkVariable<FixedString128Bytes> digest = new NetworkVariable<FixedString128Bytes>();
        private NetworkVariable<Vector3> position = new NetworkVariable<Vector3>();
        private NetworkVariable<Quaternion> rotation = new NetworkVariable<Quaternion>(Quaternion.identity);
        private NetworkVariable<bool> visibleState = new NetworkVariable<bool>();
        private NetworkVariable<FixedString4096Bytes> state = new NetworkVariable<FixedString4096Bytes>();
        private NetworkVariable<FixedString4096Bytes> visuals = new NetworkVariable<FixedString4096Bytes>();
        private NetworkVariable<FixedString4096Bytes> animation = new NetworkVariable<FixedString4096Bytes>();
        private RecipeVisualInstance visualInstance;
        private string installedVisual, appliedAnimation;
        private bool receivedPose;
        private Vector3? predictedPosition;
        private float predictionLimit;
        private Renderer[] renderers;
        private bool[] originalEnabled;
        private double nextSample;
        private string verifiedDigest;
        private byte[] verifiedRecipe;
        internal string Digest => IsSpawned ? digest.Value.ToString() : "";
        internal string State => IsSpawned ? state.Value.ToString() : "";
        internal string VisualDescription => IsSpawned ? visuals.Value.ToString() : "";
        internal string AnimationDescription => IsSpawned ? animation.Value.ToString() : "";
        internal Vector3 Position => position.Value;
        internal Quaternion Rotation => rotation.Value;

        private void Awake()
        {
            chunks = new NetworkList<FixedString4096Bytes>(null, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
            renderers = GetComponentsInChildren<Renderer>(true);
            originalEnabled = renderers.Select(value => value.enabled).ToArray();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            verifiedDigest = null; verifiedRecipe = null; nextSample = 0; receivedPose = false;
            ClearVisual(); ClearPrediction();
            if (IsServer)
            {
                chunks.Clear(); digest.Value = default; state.Value = default; visibleState.Value = false;
                visuals.Value = default; animation.Value = default;
                position.Value = transform.position; rotation.Value = transform.rotation;
            }
            ApplyVisibility();
        }

        public override void OnNetworkDespawn()
        {
            ClearVisual(); ClearPrediction();
            if (renderers != null)
                for (var i = 0; i < renderers.Length; i++) if (renderers[i] != null) renderers[i].enabled = originalEnabled[i];
            base.OnNetworkDespawn();
        }

        private void LateUpdate()
        {
            if (!IsSpawned) return;
            if (!IsServer)
            {
                var target = position.Value;
                var snap = !receivedPose || (target - transform.position).sqrMagnitude > 25;
                var blend = snap ? 1 : 1 - Mathf.Exp(-18 * Time.unscaledDeltaTime);
                transform.SetPositionAndRotation(Vector3.Lerp(transform.position, target, blend), Quaternion.Slerp(transform.rotation, rotation.Value, blend));
                receivedPose = true;
            }
            ApplyVisibility();
            if (!IsServer && visualInstance?.Root != null)
            {
                // Only the local visual child is displaced, never the carrier or its authoritative state.
                var delta = predictedPosition.HasValue ? Vector3.ClampMagnitude(predictedPosition.Value - transform.position, predictionLimit) : Vector3.zero;
                visualInstance.Root.transform.localPosition = transform.InverseTransformVector(delta);
            }
        }

        internal void SetPrediction(Vector3 value, float limit) { predictedPosition = value; predictionLimit = limit; }
        internal void ClearPrediction()
        {
            predictedPosition = null;
            if (visualInstance?.Root != null) visualInstance.Root.transform.localPosition = Vector3.zero;
        }

        private void ApplyVisibility()
        {
            if (renderers == null) return;
            var visible = !IsServer && visibleState.Value && ReadRecipe() != null;
            var reconstructed = visualInstance != null && visualInstance.Root != null && installedVisual == VisualDescription;
            visualInstance?.SetVisible(visible && reconstructed);
            if (!visible || !reconstructed) appliedAnimation = null;
            for (var i = 0; i < renderers.Length; i++)
                if (renderers[i] != null && renderers[i].enabled != (visible && !reconstructed && originalEnabled[i])) renderers[i].enabled = visible && !reconstructed && originalEnabled[i];
            if (visible && reconstructed)
            {
                var json = AnimationDescription;
                if (!string.IsNullOrEmpty(json) && appliedAnimation != json)
                {
                    try
                    {
                        var frame = JsonUtility.FromJson<RecipeAnimatorFrame>(json);
                        if (visualInstance.ApplyFrame(frame, VisualDigest(installedVisual), appliedAnimation == null)) appliedAnimation = json;
                    }
                    catch (Exception) { appliedAnimation = json; }
                }
            }
        }

        internal static string VisualDigest(string json) => NetworkRecipeBlueprint.Digest(Encoding.UTF8.GetBytes(json ?? ""));

        internal void PublishVisual(string json, Animator animator, Transform model = null, bool ragdoll = false)
        {
            if (!IsSpawned || !IsServer) throw new InvalidOperationException("Only the server can publish presentation.");
            if (!string.IsNullOrEmpty(json)) RecipeVisualFrame.Parse(json);
            var next = new FixedString4096Bytes(json ?? "");
            if (!visuals.Value.Equals(next)) visuals.Value = next;
            var sample = string.IsNullOrEmpty(json) ? "" : JsonUtility.ToJson(RecipeAnimatorFrame.Capture(animator, VisualDigest(json), model, ragdoll));
            if (Encoding.UTF8.GetByteCount(sample) > RecipeVisualFrame.MaximumBytes) sample = string.IsNullOrEmpty(json) ? "" : JsonUtility.ToJson(new RecipeAnimatorFrame { visualDigest = VisualDigest(json) });
            var animationNext = new FixedString4096Bytes(sample);
            if (!animation.Value.Equals(animationNext)) animation.Value = animationNext;
        }

        internal void InstallVisual(string description, RecipeVisualInstance candidate)
        {
            if (!IsSpawned || IsServer || description != VisualDescription) throw new InvalidOperationException("Stale observer presentation.");
            ClearVisual();
            visualInstance = candidate;
            installedVisual = description;
            ApplyVisibility();
        }

        internal void ClearVisual()
        {
            visualInstance?.SetVisible(false);
            visualInstance = null;
            installedVisual = null;
            appliedAnimation = null;
        }

        internal void PublishRecipe(byte[] bytes)
        {
            if (!IsSpawned || !IsServer || !string.IsNullOrEmpty(Digest) || bytes == null || bytes.Length == 0 || bytes.Length > NetworkRecipeBlueprint.MaximumPublicBytes)
                throw new InvalidOperationException("Only a server may initialize an immutable recipe carrier once.");
            for (var i = 0; i < bytes.Length; i += NetworkRecipeBlueprint.ChunkBytes)
                chunks.Add(new FixedString4096Bytes(Convert.ToBase64String(bytes, i, Math.Min(NetworkRecipeBlueprint.ChunkBytes, bytes.Length - i))));
            digest.Value = new FixedString128Bytes(NetworkRecipeBlueprint.Digest(bytes));
        }

        /// <summary>Late joiners receive the entire list. Do not decode until the digest matches all chunks.</summary>
        internal byte[] ReadRecipe()
        {
            if (!IsSpawned || string.IsNullOrEmpty(Digest) || chunks.Count == 0 || chunks.Count > NetworkRecipeBlueprint.MaximumChunks) return null;
            if (verifiedRecipe != null && verifiedDigest == Digest) return verifiedRecipe;
            try
            {
                var result = new List<byte>(NetworkRecipeBlueprint.MaximumPublicBytes);
                for (var i = 0; i < chunks.Count; i++)
                {
                    var part = Convert.FromBase64String(chunks[i].ToString());
                    if (part.Length == 0 || part.Length > NetworkRecipeBlueprint.ChunkBytes || i < chunks.Count - 1 && part.Length != NetworkRecipeBlueprint.ChunkBytes) return null;
                    result.AddRange(part);
                }
                var bytes = result.ToArray();
                if (NetworkRecipeBlueprint.Digest(bytes) != Digest) return null;
                verifiedDigest = Digest; verifiedRecipe = bytes;
                return bytes;
            }
            catch (FormatException) { return null; }
        }

        internal void Sample(UltimateCharacterLocomotion native, bool force = false)
        {
            if (!IsSpawned || !IsServer || native == null) throw new InvalidOperationException("Expected a live server simulation.");
            if (!force && Time.unscaledTimeAsDouble < nextSample) return;
            nextSample = Time.unscaledTimeAsDouble + 0.1;
            position.Value = native.transform.position; rotation.Value = native.transform.rotation;
            visibleState.Value = native.gameObject.activeInHierarchy;
            transform.SetPositionAndRotation(position.Value, rotation.Value);
            var health = native.GetComponent<Health>();
            var value = new PublicState
            {
                alive = health == null ? native.Alive : health.IsAlive(),
                active = native.gameObject.activeInHierarchy,
                grounded = native.Grounded, moving = native.Moving,
                health = health == null ? 0 : health.HealthValue,
                maximumHealth = health?.HealthAttribute?.MaxValue ?? 0,
                hasHealth = health != null,
                movement = native.ActiveMovementType?.GetType().Name ?? ""
            };
            var inventory = native.GetComponent<InventoryBase>();
            var equipped = new List<Equipment>();
            if (inventory != null)
                for (var slot = 0; slot < inventory.SlotCount; slot++)
                {
                    var item = inventory.GetActiveCharacterItem(slot);
                    if (item == null || item.ItemIdentifier == null) continue;
                    if (equipped.Count >= 64) { value.overflow = true; break; }
                    equipped.Add(new Equipment { slot = slot, id = item.ItemIdentifier.ID, animatorItemId = item.AnimatorItemID });
                }
            value.equipped = equipped.ToArray();
            var json = JsonUtility.ToJson(value);
            if (Encoding.UTF8.GetByteCount(json) > 4090 || value.overflow)
            {
                value.overflow = true; value.equipped = Array.Empty<Equipment>(); json = JsonUtility.ToJson(value);
            }
            var next = new FixedString4096Bytes(json);
            if (!state.Value.Equals(next)) state.Value = next;
        }

        [Serializable] internal sealed class PublicState
        {
            public int schema = 1;
            public bool alive, active, grounded, moving, hasHealth, overflow;
            public float health, maximumHealth;
            public string movement;
            public Equipment[] equipped = Array.Empty<Equipment>();
        }
        [Serializable] internal struct Equipment
        {
            public int slot, animatorItemId;
            public uint id;
        }

        /// <summary>Rejects colliders, scripts, extra network behaviours and native simulation on a carrier.</summary>
        public static void ValidatePrefab(GameObject prefab)
        {
            if (prefab == null || prefab.GetComponent<NetworkObject>() == null || prefab.GetComponentsInChildren<NetworkObject>(true).Length != 1 || prefab.GetComponent<NetworkRecipeProxy>() == null || prefab.GetComponentsInChildren<NetworkRecipeProxy>(true).Length != 1)
                throw new ArgumentException("Recipe carrier must have one root NetworkRecipeProxy.");
            foreach (var component in prefab.GetComponentsInChildren<Component>(true))
                if (component == null || !(component is Transform || component is MeshFilter || component is MeshRenderer || component is SkinnedMeshRenderer || component is NetworkObject || component is NetworkRecipeProxy))
                    throw new ArgumentException("Recipe carriers are visual-only prefabs: " + component?.GetType().Name);
        }
    }
}
