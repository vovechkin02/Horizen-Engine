using System;
using Opsive.UltimateCharacterController.Items.Actions;
using Opsive.UltimateCharacterController.Items.Actions.Modules.Melee;
using Opsive.UltimateCharacterController.Utility;
using UnityEngine;

namespace Horizen.Characters.Inventory
{
    /// <summary>Initializes the native perspective hitbox module from colliders on cloned weapon visuals.</summary>
    [Serializable]
    [UnityEngine.Scripting.Preserve]
    public sealed class RecipeHitboxCollision : LerpedHitboxCollision
    {
        internal void Configure(MeleeHitbox[] first, MeleeHitbox[] third, int density)
        {
            m_Hitboxes = new ItemPerspectiveProperty<MeleeHitbox[]>();
#if FIRST_PERSON_CONTROLLER
            m_Hitboxes.SetFirstPersonValue(first);
#endif
#if THIRD_PERSON_CONTROLLER
            m_Hitboxes.SetThirdPersonValue(third);
#endif
            Density = density;
        }
    }
}
