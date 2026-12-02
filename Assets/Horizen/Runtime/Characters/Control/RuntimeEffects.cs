using System;
using Opsive.Shared.Audio;
using Opsive.Shared.StateSystem;
using Opsive.UltimateCharacterController.Character.Effects;
using UnityEngine;
using UnityEngine.Scripting;

namespace Horizen.Characters.Control
{
    /// <summary>Uses native stomp behavior while correcting its initial active index for the inspected UCC revision.</summary>
    [Serializable, Preserve]
    public sealed class RuntimeBossStomp : BossStomp
    {
        public override bool CanStartEffect() => base.CanStartEffect() && m_CharacterLocomotion.ActiveEffectsCount == 0;

        protected override void EffectStarted()
        {
            ActiveIndex = m_CharacterLocomotion.ActiveEffectsCount - 1;
            base.EffectStarted();
        }
    }

    /// <summary>Native audio effect with cancellable lifetime instead of the vendor's uncancellable delayed stop.</summary>
    [Serializable, Preserve]
    public sealed class RuntimeAudioClipEffect : PlayAudioClip
    {
        [NonSerialized] private PlayResult playback;
        [NonSerialized] private AudioClip playingClip;
        public override bool CanStartEffect() => m_CharacterLocomotion.ActiveEffectsCount == 0 && AudioClipSet != null && AudioClipSet.AudioClips != null && AudioClipSet.AudioClips.Length > 0;

        protected override void EffectStarted()
        {
            ActiveIndex = m_CharacterLocomotion.ActiveEffectsCount - 1;
            if (!string.IsNullOrEmpty(m_State)) StateManager.SetState(m_GameObject, m_State, true);
            playback = AudioClipSet.PlayAudioClip(m_GameObject);
            playingClip = playback.AudioSource != null ? playback.AudioSource.clip : null;
        }

        public override void Update()
        {
            if (playback.AudioSource == null || playback.AudioSource.clip != playingClip || !playback.AudioSource.isPlaying)
                StopEffect();
        }

        protected override void EffectStopped()
        {
            try
            {
                if (playback.AudioSource != null && playback.AudioSource.clip == playingClip) AudioClipSet.Stop(m_GameObject, playback);
            }
            finally
            {
                playback = PlayResult.None;
                playingClip = null;
                base.EffectStopped();
            }
        }
    }
}
