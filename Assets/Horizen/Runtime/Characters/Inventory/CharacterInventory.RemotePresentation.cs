using System;
using System.Collections.Generic;
using Horizen.Networking.Characters;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Items;
using Opsive.UltimateCharacterController.ThirdPersonController.Items;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters.Inventory
{
    internal sealed partial class CharacterInventory
    {
        /// <summary>Reads only equipped third-person visual addresses and native mount transforms.</summary>
        internal RecipeVisualFrame.Gear[] RemoteEquipment(Transform model)
        {
            if (!Available) return Array.Empty<RecipeVisualFrame.Gear>();
            var result = new List<RecipeVisualFrame.Gear>();
            for (var slot = 0; slot < native.SlotCount; slot++)
            {
                var item = native.GetActiveCharacterItem(slot);
                if (item == null || !itemRecipes.TryGetValue(item, out var recipe)) continue;
                var options = recipe.Table.Get("options").Table;
                var first = options.Get("firstPerson").IsNil() || Boolean(options.Get("firstPerson"));
                var address = options.Get("thirdPersonModel");
                var controller = options.Get("thirdPersonAnimator");
                if (address.IsNil() && !first) { address = options.Get("model"); controller = options.Get("animator"); }
                if (address.IsNil()) continue;
                var visual = item.GetComponent<ThirdPersonPerspectiveItem>()?.Object;
                if (visual == null || visual.transform.parent == null) continue;
                var rootMount = visual.transform.parent == record.Entity.Object.transform;
                var part = RecipeVisualFrame.FromTransform(String(address), controller.IsNil() ? null : String(controller), rootMount ? "." : RecipeVisualFrame.RelativePath(model, visual.transform.parent), visual.transform, slot);
                part.rootMount = rootMount;
                var attachments = new List<RecipeVisualFrame.Part>();
                foreach (var attachment in ParseAttachments(options.Get("attachments")))
                {
                    if (attachment.Perspective == "first") continue;
                    attachments.Add(new RecipeVisualFrame.Part { address = attachment.Address, mount = attachment.Path, position = attachment.Position, rotation = attachment.Rotation.normalized, scale = attachment.Scale });
                }
                result.Add(new RecipeVisualFrame.Gear { visual = part, attachments = attachments.ToArray() });
                if (result.Count > 16) throw new InvalidOperationException("Remote equipment capacity exceeded.");
            }
            return result.ToArray();
        }

        internal int GeneratedItemCount => ValidItems(null).Length;

        internal DynValue RemoveNetworkInstance(DynValue identity, ServerRecipePermit permit)
        {
            RequireRecipeMutation(permit);
            var item = Instance(identity);
            DetachInstance(item, CaptureState(item, permit), permit);
            return DynValue.True;
        }
    }
}
