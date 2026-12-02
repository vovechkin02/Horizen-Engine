using System;
using System.Linq;
using Horizen.Entities;
using Horizen.Networking;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Items;
using Opsive.UltimateCharacterController.Inventory;
using Opsive.UltimateCharacterController.Objects;
using Opsive.UltimateCharacterController.Objects.CharacterAssist;
using Opsive.UltimateCharacterController.Utility.Builders;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters.Inventory
{
    internal sealed partial class CharacterInventory
    {
        private sealed class ItemAttachment
        {
            internal string Address, Path, Perspective;
            internal Vector3 Position, Scale;
            internal Quaternion Rotation;
            internal LuaOperation Load;
        }

        private static ItemAttachment[] ParseAttachments(DynValue value)
        {
            if (value.IsNil()) return Array.Empty<ItemAttachment>();
            var list = Table(value);
            if (list.MetaTable != null || list.Length > 16 || list.Pairs.Count() != list.Length) throw new ArgumentException("Expected up to 16 contiguous attachments.");
            var result = new ItemAttachment[list.Length];
            for (var i = 0; i < result.Length; i++)
            {
                var entry = Table(list.Get(i + 1)); Keys(entry, "prefab", "path", "perspective", "position", "rotation", "scale");
                var perspective = entry.Get("perspective").IsNil() ? "both" : String(entry.Get("perspective"));
                if (perspective != "first" && perspective != "third" && perspective != "both") throw new ArgumentException("Invalid attachment perspective.");
                var scale = entry.Get("scale").IsNil() ? Vector3.one : Vector(entry.Get("scale"));
                if (scale.x <= 0 || scale.y <= 0 || scale.z <= 0 || scale.sqrMagnitude > 30000) throw new ArgumentException("Invalid attachment scale.");
                result[i] = new ItemAttachment { Address = String(entry.Get("prefab")), Path = entry.Get("path").IsNil() ? "." : String(entry.Get("path")), Perspective = perspective,
                    Position = entry.Get("position").IsNil() ? Vector3.zero : Vector(entry.Get("position")), Rotation = entry.Get("rotation").IsNil() ? Quaternion.identity : Rotation(entry.Get("rotation")), Scale = scale };
            }
            return result;
        }

        private static void ValidateVisual(GameObject prefab)
        {
            if (prefab == null) return;
            NetworkAuthority.RequireLocalHierarchy(prefab);
            if (prefab.scene.IsValid() || prefab.GetComponentInChildren<CharacterItem>(true) != null || prefab.GetComponentInChildren<UltimateCharacterLocomotion>(true) != null || prefab.GetComponentInChildren<ItemPickupBase>(true) != null || prefab.GetComponentInChildren<TrajectoryObject>(true) != null)
                throw new ArgumentException("Expected a visual-only prefab, not a native item, character, pickup or projectile.");
        }

        private static void ValidateProjectile(GameObject prefab, ItemBuilder.ActionType type)
        {
            NetworkAuthority.RequireLocalHierarchy(prefab);
            if (prefab == null || prefab.scene.IsValid() || prefab.GetComponent<Collider>() == null || prefab.GetComponentInChildren<CharacterItem>(true) != null || prefab.GetComponentInChildren<UltimateCharacterLocomotion>(true) != null)
                throw new ArgumentException("Expected a native projectile prefab with a root collider.");
            if (type == ItemBuilder.ActionType.Shootable && prefab.GetComponent<Projectile>() == null) throw new ArgumentException("Projectile shooter requires a native UCC Projectile component.");
            if (type == ItemBuilder.ActionType.Throwable && prefab.GetComponent<TrajectoryObject>() == null) throw new ArgumentException("Throwable requires a native UCC TrajectoryObject.");
        }

        private static void ValidatePickupPrefab(GameObject prefab)
        {
            NetworkAuthority.RequireLocalHierarchy(prefab);
            if (prefab == null || prefab.scene.IsValid() || prefab.GetComponent<ItemPickup>() == null) throw new ArgumentException("Expected an authored native ItemPickup prefab.");
        }

        private static CharacterItemSlot FindPresentationSlot(GameObject root, int slot, bool firstPerson)
        {
            CharacterItemSlot result = null;
            foreach (var candidate in root.GetComponentsInChildren<CharacterItemSlot>(true))
            {
                if (candidate.ID != slot) continue;
#if FIRST_PERSON_CONTROLLER
                var first = candidate.GetComponentInParent<Opsive.UltimateCharacterController.FirstPersonController.Character.FirstPersonObjects>(true) != null;
                if (first != firstPerson) continue;
#else
                if (firstPerson) throw new InvalidOperationException("First-person support is not installed.");
#endif
                if (result != null) throw new InvalidOperationException("Ambiguous presentation slot; use an authored item for multi-model slot layouts.");
                result = candidate;
            }
            return result ?? throw new InvalidOperationException("No matching presentation slot.");
        }

        private void InstallAttachments(GameObject item, ItemAttachment[] attachments)
        {
            Transform first = null;
#if FIRST_PERSON_CONTROLLER
            first = item.GetComponent<Opsive.UltimateCharacterController.FirstPersonController.Items.FirstPersonPerspectiveItem>()?.VisibleItem?.transform;
#endif
            var third = item.GetComponent<Opsive.UltimateCharacterController.ThirdPersonController.Items.ThirdPersonPerspectiveItem>()?.Object?.transform;
            foreach (var attachment in attachments)
            {
                var prefab = (GameObject)assets.Resolve(attachment.Load.Result).Value;
                var count = 0;
                void Add(Transform visual)
                {
                    if (visual == null) return;
                    var parent = attachment.Path == "." ? visual : visual.Find(attachment.Path);
                    if (parent == null) throw new ArgumentException("Unknown attachment mount: " + attachment.Path);
                    var clone = UnityEngine.Object.Instantiate(prefab, parent, false);
                    clone.transform.localPosition = attachment.Position; clone.transform.localRotation = attachment.Rotation; clone.transform.localScale = attachment.Scale;
                    count++;
                }
                if (attachment.Perspective != "third") Add(first);
                if (attachment.Perspective != "first") Add(third);
                if (count == 0) throw new ArgumentException("Attachment requires a matching perspective visual.");
            }
        }
    }
}
