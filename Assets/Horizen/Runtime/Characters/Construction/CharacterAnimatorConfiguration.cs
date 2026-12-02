using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Assets;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character.Abilities;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters.Construction
{
    /// <summary>Reconfigures clips while retaining the authored UCC animator state machine and parameter layout.</summary>
    internal sealed class CharacterAnimatorConfiguration : IDisposable
    {
        private readonly CharacterService.Record record;
        private readonly AssetService assets;
        private readonly LuaScheduler scheduler;
        private readonly ResourceScope resources;
        private readonly Dictionary<Animator, Entry> entries = new Dictionary<Animator, Entry>();
        private bool disposed;
        private bool loading;
        internal bool HasOverrides => loading || entries.Count != 0;

        internal CharacterAnimatorConfiguration(CharacterService.Record record, AssetService assets, LuaScheduler scheduler)
        {
            this.record = record;
            this.assets = assets;
            this.scheduler = scheduler;
            resources = record.Entity.Scope.CreateChild("character-animator-overrides");
        }

        private void Check(Animator animator)
        {
            record.Control.CheckMutation();
            if (disposed || !record.Entity.Owned || animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null)
                throw new InvalidOperationException("Clip overrides require an active animator on an engine-owned character.");
            if (record.Locomotion.GetAbility<Ragdoll>()?.IsActive == true || record.Control.Abilities().Any(ability => ability.IsActive))
                throw new InvalidOperationException("Stop active abilities before replacing animation clips.");
        }

        internal DynValue Set(Animator animator, Table definitions)
        {
            Check(animator);
            if (loading) throw new InvalidOperationException("Another animation configuration is pending.");
            if (definitions.MetaTable != null) throw new ArgumentException("Expected plain clip override map.");
            var addresses = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in definitions.Pairs)
            {
                if (addresses.Count >= 64) throw new ArgumentException("At most 64 clip overrides are supported.");
                addresses.Add(String(pair.Key), String(pair.Value));
            }
            var existing = entries.TryGetValue(animator, out var value) ? value : null;
            if (existing != null && animator.runtimeAnimatorController != existing.Controller) throw new InvalidOperationException("Animator controller was replaced externally.");
            var original = existing?.Original ?? animator.runtimeAnimatorController;
            var nativeBase = original is AnimatorOverrideController authored ? authored.runtimeAnimatorController : original;
            var source = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            if (original is AnimatorOverrideController originalOverrides) originalOverrides.GetOverrides(source);
            else foreach (var clip in nativeBase.animationClips.Distinct()) source.Add(new KeyValuePair<AnimationClip, AnimationClip>(clip, null));
            foreach (var name in addresses.Keys)
                if (source.Count(pair => pair.Key != null && pair.Key.name == name) != 1) throw new ArgumentException("Missing or ambiguous original clip: " + name);
            var staging = resources.CreateChild("pending-animation-overrides");
            loading = true;
            try
            {
                var loads = addresses.ToDictionary(pair => pair.Key, pair => assets.Load(pair.Value, "animationClip", staging), StringComparer.Ordinal);
                return scheduler.Token(scheduler.CreateOperation(staging, operation =>
                {
                    Check(animator);
                    if (animator.runtimeAnimatorController != (existing?.Controller ?? original)) throw new InvalidOperationException("Animator changed during asset loading.");
                    foreach (var load in loads.Values)
                    {
                        if (!load.IsDone) return;
                        if (load.Error != null) throw new InvalidOperationException(load.Error);
                    }
                    var owner = resources.CreateChild("active-animation-overrides");
                    AnimatorOverrideController controller = null;
                    try
                    {
                        controller = new AnimatorOverrideController(nativeBase) { name = original.name + " (Horizen Overrides)", hideFlags = HideFlags.DontSave };
                        var overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                        foreach (var pair in source)
                        {
                            var clip = pair.Value;
                            if (loads.TryGetValue(pair.Key.name, out var load))
                            {
                                var lease = assets.Resolve(load.Result);
                                clip = (AnimationClip)lease.Value;
                                if (clip == null || clip.legacy) throw new ArgumentException("Expected a non-legacy animation clip.");
                                lease.TransferTo(owner);
                            }
                            overrides.Add(new KeyValuePair<AnimationClip, AnimationClip>(pair.Key, clip));
                        }
                        controller.ApplyOverrides(overrides);
                        animator.runtimeAnimatorController = controller;
                    }
                    catch
                    {
                        if (controller != null && animator != null && animator.runtimeAnimatorController == controller) animator.runtimeAnimatorController = existing?.Controller ?? original;
                        EntityService.DestroyObject(controller);
                        owner.Dispose();
                        throw;
                    }
                    entries[animator] = new Entry(original, controller, owner);
                    existing?.Dispose();
                    operation.Complete(DynValue.True);
                }, () => { loading = false; staging.Dispose(); }));
            }
            catch { loading = false; staging.Dispose(); throw; }
        }

        internal bool Reset(Animator animator)
        {
            Check(animator);
            if (loading) throw new InvalidOperationException("Animation configuration pending.");
            if (!entries.TryGetValue(animator, out var entry)) return false;
            if (animator.runtimeAnimatorController != entry.Controller) throw new InvalidOperationException("Animator controller was replaced externally.");
            animator.runtimeAnimatorController = entry.Original;
            entries.Remove(animator);
            entry.Dispose();
            return true;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (var pair in entries)
            {
                if (pair.Key != null && pair.Key.runtimeAnimatorController == pair.Value.Controller) pair.Key.runtimeAnimatorController = pair.Value.Original;
                pair.Value.Dispose();
            }
            entries.Clear();
            resources.Dispose();
        }

        private sealed class Entry : IDisposable
        {
            internal readonly RuntimeAnimatorController Original;
            internal readonly AnimatorOverrideController Controller;
            private readonly ResourceScope owner;
            internal Entry(RuntimeAnimatorController original, AnimatorOverrideController controller, ResourceScope owner)
            {
                Original = original;
                Controller = controller;
                this.owner = owner;
            }
            public void Dispose()
            {
                EntityService.DestroyObject(Controller);
                owner.Dispose();
            }
        }
    }
}
