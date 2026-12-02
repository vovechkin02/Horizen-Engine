using System;
using Horizen.Networking;
using Opsive.UltimateCharacterController.Character.Abilities;
using UnityEngine;
using UnityEngine.Scripting;

namespace Horizen.Characters.Control
{
    /// <summary>A native manual ability with Lua-configured input and Animator parameters. No VM calls occur in native callbacks.</summary>
    [Serializable, Preserve]
    public sealed class LuaAbility : Ability
    {
        [NonSerialized] internal LuaCapabilityDefinition Definition;
        [NonSerialized] internal float StartedAt;
        public override bool IsConcurrent => Definition?.Concurrent ?? true;
        public override int AbilityIntData { get => Definition?.AnimatorInt ?? 0; set { } }
        public override float AbilityFloatData => Definition?.AnimatorFloat ?? 0;

        internal void Configure(LuaCapabilityDefinition definition)
        {
            Definition = definition;
            StartType = AbilityStartType.Manual;
            StopType = AbilityStopType.Manual;
            AllowPositionalInput = definition.AllowPosition;
            AllowRotationalInput = definition.AllowRotation;
            AbilityIndexParameter = definition.AnimatorIndex;
        }

        /// <summary>Evaluates portable activation conditions in native code; no Lua callback runs in the physics traversal.</summary>
        internal bool ConditionsMet => Definition != null && m_CharacterLocomotion != null && Definition.Gate &&
            (Definition.GroundedCondition == "any" || (Definition.GroundedCondition == "grounded") == m_CharacterLocomotion.Grounded) &&
            m_CharacterLocomotion.Velocity.sqrMagnitude >= Definition.MinimumSpeed * Definition.MinimumSpeed;

        public override bool CanStartAbility() => ConditionsMet && !NetworkAuthority.SessionActive && !NetworkAuthority.IsNetworked(m_GameObject) && base.CanStartAbility();

        protected override void AbilityStarted()
        {
            StartedAt = Time.time;
            base.AbilityStarted();
        }
    }
}
