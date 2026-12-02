using System;
using System.Collections.Generic;
using System.Text;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Inventory;
using Opsive.UltimateCharacterController.Items.Actions;
using Opsive.UltimateCharacterController.Items.Actions.Modules.Shootable;
using Opsive.UltimateCharacterController.Traits;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Horizen.Networking.Characters
{
    /// <summary>Publishes bounded server-observed native character state without simulating a second character.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject), typeof(UltimateCharacterLocomotion))]
    public sealed class CharacterReplication : NetworkBehaviour
    {
        // Public state is visible to observers. Full inventory and attribute data are private to owner/server.
        private NetworkVariable<FixedString4096Bytes> publicState = new NetworkVariable<FixedString4096Bytes>(default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private NetworkVariable<FixedString4096Bytes> privateState = new NetworkVariable<FixedString4096Bytes>(default, NetworkVariableReadPermission.Owner, NetworkVariableWritePermission.Server);
        private UltimateCharacterLocomotion locomotion;
        private Health health;
        private AttributeManager attributes;
        private InventoryBase inventory;
        private double nextSample;
        private int spawnFrame;
        private bool warned;
        internal bool Ready => IsSpawned && Time.frameCount > spawnFrame && locomotion != null && locomotion.ActiveMovementType != null;
        internal string PublicJson => IsSpawned ? publicState.Value.ToString() : "";
        internal string PrivateJson => IsSpawned && (IsServer || IsOwner) ? privateState.Value.ToString() : "";

        public override void OnNetworkSpawn()
        {
            locomotion = GetComponent<UltimateCharacterLocomotion>();
            health = GetComponent<Health>();
            attributes = GetComponent<AttributeManager>();
            inventory = GetComponent<InventoryBase>();
            spawnFrame = Time.frameCount;
            nextSample = 0;
            warned = false;
            if (IsServer)
            {
                publicState.Value = default;
                privateState.Value = default;
            }
        }

        public override void OnNetworkDespawn()
        {
            locomotion = null;
            health = null;
            attributes = null;
            inventory = null;
        }

        internal void Sample()
        {
            if (!IsServer || !Ready || Time.unscaledTimeAsDouble < nextSample) return;
            nextSample = Time.unscaledTimeAsDouble + 0.2;
            try { Publish(); }
            catch (Exception exception)
            {
                if (!warned) { warned = true; Debug.LogWarning("Horizen character snapshot unavailable: " + exception.Message, this); }
                publicState.Value = new FixedString4096Bytes("{\"schema\":1,\"unavailable\":true}");
                privateState.Value = default;
            }
        }

        /// <summary>Samples the native state after initialization. No remote state is applied to UCC.</summary>
        private void Publish()
        {
            var state = new PublicSnapshot
            {
                alive = health != null ? health.IsAlive() : locomotion.Alive,
                hasHealth = health != null,
                health = health != null ? health.HealthValue : 0,
                maximumHealth = health != null ? health.HealthAttribute?.MaxValue ?? 0 : 0,
                shield = health != null ? health.ShieldValue : 0,
                maximumShield = health != null ? health.ShieldAttribute?.MaxValue ?? 0 : 0,
                grounded = locomotion.Grounded,
                moving = locomotion.Moving,
                movementType = locomotion.ActiveMovementType?.GetType().Name ?? "",
                firstPerson = locomotion.ActiveMovementType.FirstPersonPerspective,
                position = transform.position,
                rotation = transform.rotation,
                velocity = locomotion.Velocity,
                model = BoundedName(GetComponent<ModelManager>()?.ActiveModel?.name ?? "")
            };
            var abilities = new List<AbilityState>();
            var equipped = new List<EquipmentState>();
            var weapons = new List<WeaponState>();
            var items = new List<ItemState>();
            var values = new List<AttributeState>();
            var privateOverflow = false;
            foreach (var ability in locomotion.Abilities ?? Array.Empty<Opsive.UltimateCharacterController.Character.Abilities.Ability>())
                if (ability != null && ability.IsActive)
                {
                    if (abilities.Count < 128) abilities.Add(new AbilityState { index = ability.Index + 1, type = ability.GetType().Name }); else state.overflow = true;
                }
            foreach (var ability in locomotion.ItemAbilities ?? Array.Empty<Opsive.UltimateCharacterController.Character.Abilities.Items.ItemAbility>())
                if (ability != null && ability.IsActive)
                {
                    if (abilities.Count < 128) abilities.Add(new AbilityState { index = ability.Index + 1, type = ability.GetType().Name, item = true }); else state.overflow = true;
                }
            if (inventory != null)
            {
                foreach (var identifier in inventory.GetAllItemIdentifiers())
                {
                    if (identifier == null) continue;
                    var amount = inventory.GetItemIdentifierAmount(identifier);
                    if (amount > 0)
                    {
                        if (items.Count < 256) items.Add(new ItemState { id = identifier.ID, amount = amount }); else privateOverflow = true;
                    }
                }
                for (var slot = 0; slot < inventory.SlotCount; slot++)
                {
                    var item = inventory.GetActiveCharacterItem(slot);
                    if (item == null || item.ItemIdentifier == null) continue;
                    if (equipped.Count < 128) equipped.Add(new EquipmentState { slot = slot, id = item.ItemIdentifier.ID, animatorItemId = item.AnimatorItemID }); else state.overflow = true;
                    foreach (var action in item.ItemActions ?? Array.Empty<CharacterItemAction>())
                        if (action is ShootableAction weapon && weapon.MainClipModule != null && weapon.MainAmmoModule != null)
                        {
                            if (weapons.Count < 128) weapons.Add(new WeaponState { slot = slot, action = action.ID, clip = weapon.ClipRemainingCount, capacity = weapon.ClipSize, reserve = weapon.AmmoRemainingCount, reloading = weapon.MainReloaderModule != null && weapon.IsReloading() }); else privateOverflow = true;
                        }
                }
            }
            if (attributes != null)
                foreach (var attribute in attributes.Attributes ?? Array.Empty<Opsive.UltimateCharacterController.Traits.Attribute>())
                    if (attribute != null)
                    {
                        if (values.Count < 128) values.Add(new AttributeState { name = attribute.Name, value = attribute.Value, min = attribute.MinValue, max = attribute.MaxValue }); else privateOverflow = true;
                    }
            // Stable ordering prevents spurious updates when native collection iteration order changes.
            items.Sort((a, b) => a.id.CompareTo(b.id));
            values.Sort((a, b) => StringComparer.Ordinal.Compare(a.name, b.name));
            state.abilities = abilities.ToArray(); state.equipped = equipped.ToArray();
            var detail = new PrivateSnapshot { items = items.ToArray(), attributes = values.ToArray(), weapons = weapons.ToArray() };
            var visible = JsonUtility.ToJson(state);
            if (state.overflow || !Fits(visible))
            {
                state.overflow = true; state.abilities = Array.Empty<AbilityState>(); state.equipped = Array.Empty<EquipmentState>();
                visible = JsonUtility.ToJson(state);
            }
            var confidential = JsonUtility.ToJson(detail);
            if (privateOverflow || !Fits(confidential)) confidential = JsonUtility.ToJson(new PrivateSnapshot { overflow = true });
            var publicValue = new FixedString4096Bytes(visible);
            var privateValue = new FixedString4096Bytes(confidential);
            if (!publicState.Value.Equals(publicValue)) publicState.Value = publicValue;
            if (!privateState.Value.Equals(privateValue)) privateState.Value = privateValue;
        }

        // FixedString4096Bytes has 4093 usable bytes. Leave explicit headroom for version compatibility.
        private static string BoundedName(string value) => value.Length <= 128 ? value : value.Substring(0, 128);
        private static bool Fits(string value) => Encoding.UTF8.GetByteCount(value) <= 4090;

        [Serializable] internal sealed class PublicSnapshot
        {
            public int schema = 1;
            public bool unavailable, overflow, alive, hasHealth, grounded, moving, firstPerson;
            public float health, maximumHealth, shield, maximumShield;
            public string movementType, model;
            public Vector3 position, velocity;
            public Quaternion rotation;
            public AbilityState[] abilities = Array.Empty<AbilityState>();
            public EquipmentState[] equipped = Array.Empty<EquipmentState>();
        }
        [Serializable] internal sealed class PrivateSnapshot
        {
            public int schema = 1;
            public bool overflow;
            public ItemState[] items = Array.Empty<ItemState>();
            public AttributeState[] attributes = Array.Empty<AttributeState>();
            public WeaponState[] weapons = Array.Empty<WeaponState>();
        }
        [Serializable] internal sealed class AbilityState { public int index; public string type; public bool item; }
        [Serializable] internal sealed class EquipmentState { public int slot; public uint id; public int animatorItemId; }
        [Serializable] internal sealed class ItemState { public uint id; public int amount; }
        [Serializable] internal sealed class AttributeState { public string name; public float value, min, max; }
        [Serializable] internal sealed class WeaponState { public int slot, action, clip, capacity, reserve; public bool reloading; }
    }
}
