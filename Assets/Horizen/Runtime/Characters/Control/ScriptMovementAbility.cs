using System;
using Opsive.UltimateCharacterController.Character.Abilities;
using UnityEngine;
using UnityEngine.Scripting;

namespace Horizen.Characters.Control
{
    /// <summary>Supplies desired input to UCC's simulation, without invoking Move twice or writing transforms.</summary>
    [Serializable, Preserve]
    public sealed class ScriptMovementAbility : Ability
    {
        [NonSerialized] internal Vector2 RequestedInput;
        [NonSerialized] internal Vector3? Facing;
        [NonSerialized] internal float TurnRate = 360;
        [NonSerialized] internal bool WorldSpace;
        public override bool IsConcurrent => true;

        /// <summary>Apply the current command during the native ability update phase.</summary>
        public override void Update()
        {
            base.Update();
            if (!IsActive) return;
#if ULTIMATE_CHARACTER_CONTROLLER_MULTIPLAYER
            // Remote activation is a presentation state, not permission to run movement input.
            if (m_CharacterLocomotion.NetworkInfo != null && !m_CharacterLocomotion.NetworkInfo.HasAuthority()) return;
#endif
            var allowPosition = true;
            var allowRotation = true;
            var speed = 1f;
            for (var i = 0; i < m_CharacterLocomotion.ActiveAbilityCount; i++)
            {
                var active = m_CharacterLocomotion.ActiveAbilities[i];
                if (active == this || active == null) continue;
                allowPosition &= active.AllowPositionalInput;
                allowRotation &= active.AllowRotationalInput;
                if (active is SpeedChange change) speed *= change.SpeedChangeMultiplier;
            }
            for (var i = 0; i < m_CharacterLocomotion.ActiveItemAbilityCount; i++)
            {
                var active = m_CharacterLocomotion.ActiveItemAbilities[i];
                if (active == null) continue;
                allowPosition &= active.AllowPositionalInput;
                allowRotation &= active.AllowRotationalInput;
            }
            var input = RequestedInput;
            if (WorldSpace)
            {
                var local = m_Transform.InverseTransformDirection(new Vector3(input.x, 0, input.y));
                input = new Vector2(local.x, local.z);
            }
            m_CharacterLocomotion.InputVector = allowPosition ? input * speed : Vector2.zero;
            if (allowRotation && Facing.HasValue)
            {
                var direction = Vector3.ProjectOnPlane(Facing.Value, m_CharacterLocomotion.Up);
                var forward = Vector3.ProjectOnPlane(m_Transform.forward, m_CharacterLocomotion.Up);
                if (direction.sqrMagnitude > 0.000001f && forward.sqrMagnitude > 0.000001f)
                {
                    var angle = Vector3.SignedAngle(forward, direction, m_CharacterLocomotion.Up);
                    var limit = TurnRate * Time.fixedDeltaTime;
                    m_CharacterLocomotion.DeltaRotation = new Vector3(0, Mathf.Clamp(angle, -limit, limit), 0);
                }
            }
        }

        protected override void AbilityStopped(bool force)
        {
            RequestedInput = Vector2.zero;
            Facing = null;
            base.AbilityStopped(force);
        }
    }
}
