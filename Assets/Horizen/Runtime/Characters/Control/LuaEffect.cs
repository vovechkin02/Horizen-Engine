using System;
using Horizen.Networking;
using Opsive.UltimateCharacterController.Character.Effects;
using UnityEngine;
using UnityEngine.Scripting;

namespace Horizen.Characters.Control
{
    /// <summary>A native effect whose start/stop notifications are delivered through the deferred character event bus.</summary>
    [Serializable, Preserve]
    public sealed class LuaEffect : Effect
    {
        [NonSerialized] internal LuaCapabilityDefinition Definition;
        [NonSerialized] internal float StartedAt;
        public override bool CanStartEffect() => Definition != null && !NetworkAuthority.SessionActive && !NetworkAuthority.IsNetworked(m_GameObject) && base.CanStartEffect();

        protected override void EffectStarted()
        {
            StartedAt = Time.time;
            base.EffectStarted();
        }
    }
}
