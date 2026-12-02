using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Assets;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay.Animation
{
    /// <summary>Exposes generic Animator controls and protects native UCC animation ownership.</summary>
    internal sealed class AnimationBindings
    {
        private readonly Script script;
        private readonly EntityService entities;
        private readonly AssetService assets;
        private readonly LuaScheduler scheduler;
        private readonly Dictionary<EntityId, AnimatorHandle> handles = new Dictionary<EntityId, AnimatorHandle>();
        internal AnimationBindings(Script script, EntityService entities, AssetService assets, LuaScheduler scheduler)
        { this.script = script; this.entities = entities; this.assets = assets; this.scheduler = scheduler; }

        internal void Register()
        {
            var module = new Table(script);
            script.Globals.Set("Animation", DynValue.NewTable(module));
            Bind(module, "forEntity", 1, 2, a =>
            {
                var entity = entities.Resolve(a[0]);
                var path = a.Count == 2 ? String(a[1]) : ".";
                var transform = path == "." ? entity.Object.transform : entity.Object.transform.Find(path);
                if (transform == null) throw new ArgumentException("Animator path not found.");
                var animator = transform.GetComponent<Animator>();
                if (animator == null) return DynValue.Nil;
                var id = animator.GetEntityId();
                if (handles.TryGetValue(id, out var existing) && existing.Alive && existing.Native == animator) return existing.Handle;
                var handle = new AnimatorHandle(this, entity, animator);
                handles[id] = handle;
                return handle.Handle;
            });
        }

        internal static DynValue State(Script script, Animator animator, int layer, bool next = false)
        {
            if (!animator.isInitialized) throw new InvalidOperationException("Animator has not initialized.");
            if (next && !animator.IsInTransition(layer)) return DynValue.Nil;
            var state = next ? animator.GetNextAnimatorStateInfo(layer) : animator.GetCurrentAnimatorStateInfo(layer);
            var table = new Table(script);
            table.Set("fullPathHash", DynValue.NewNumber(state.fullPathHash));
            table.Set("shortNameHash", DynValue.NewNumber(state.shortNameHash));
            table.Set("normalizedTime", DynValue.NewNumber(state.normalizedTime));
            table.Set("length", DynValue.NewNumber(state.length));
            table.Set("speed", DynValue.NewNumber(state.speed));
            table.Set("speedMultiplier", DynValue.NewNumber(state.speedMultiplier));
            table.Set("loop", DynValue.NewBoolean(state.loop));
            table.Set("inTransition", DynValue.NewBoolean(animator.IsInTransition(layer)));
            return DynValue.NewTable(table);
        }

        internal static DynValue Parameters(Script script, Animator animator)
        {
            var list = new Table(script); var i = 0;
            foreach (var parameter in animator.parameters)
            {
                var table = new Table(script);
                table.Set("name", DynValue.NewString(parameter.name)); table.Set("type", DynValue.NewString(parameter.type.ToString()));
                list.Set(++i, DynValue.NewTable(table));
            }
            return DynValue.NewTable(list);
        }
        internal static int Layer(Animator animator, DynValue value) => StageNineValues.Integer(value, 0, animator.layerCount - 1);
        internal static AnimatorControllerParameter Parameter(Animator animator, string name, bool protectedCharacter, bool writable)
        {
            if (writable && protectedCharacter && !name.StartsWith("Game_", StringComparison.Ordinal)) throw new InvalidOperationException("Only Game_ animator parameters are writable on UCC characters.");
            return animator.parameters.FirstOrDefault(p => p.name == name) ?? throw new ArgumentException("Unknown animator parameter.");
        }
        internal static DynValue ReadParameter(Animator animator, string name)
        {
            switch (Parameter(animator, name, false, false).type)
            {
                case AnimatorControllerParameterType.Bool: return DynValue.NewBoolean(animator.GetBool(name));
                case AnimatorControllerParameterType.Float: return DynValue.NewNumber(animator.GetFloat(name));
                case AnimatorControllerParameterType.Int: return DynValue.NewNumber(animator.GetInteger(name));
                default: throw new ArgumentException("Triggers are write-only.");
            }
        }
        internal static void WriteParameter(Animator animator, string name, DynValue value, bool character)
        {
            switch (Parameter(animator, name, character, true).type)
            {
                case AnimatorControllerParameterType.Bool: animator.SetBool(name, Boolean(value)); break;
                case AnimatorControllerParameterType.Float: animator.SetFloat(name, Number(value)); break;
                case AnimatorControllerParameterType.Int: animator.SetInteger(name, StageNineValues.Integer(value, int.MinValue, int.MaxValue)); break;
                default: throw new ArgumentException("Use trigger/resetTrigger for triggers.");
            }
        }
        internal static void Trigger(Animator animator, string name, bool reset, bool character)
        {
            if (Parameter(animator, name, character, true).type != AnimatorControllerParameterType.Trigger) throw new ArgumentException("Expected a trigger parameter.");
            if (reset) animator.ResetTrigger(name); else animator.SetTrigger(name);
        }
        internal static DynValue Layers(Script script, Animator animator)
        {
            var list = new Table(script);
            for (var i = 0; i < animator.layerCount; i++)
            {
                var table = new Table(script); table.Set("index", DynValue.NewNumber(i)); table.Set("name", DynValue.NewString(animator.GetLayerName(i)));
                table.Set("weight", DynValue.NewNumber(animator.GetLayerWeight(i))); list.Set(i + 1, DynValue.NewTable(table));
            }
            return DynValue.NewTable(list);
        }
        internal static DynValue Clips(Script script, Animator animator)
        {
            var list = new Table(script); var i = 0;
            if (animator.runtimeAnimatorController != null)
                foreach (var clip in animator.runtimeAnimatorController.animationClips)
                {
                    if (clip == null) continue;
                    var item = new Table(script); item.Set("name", DynValue.NewString(clip.name)); item.Set("length", DynValue.NewNumber(clip.length));
                    item.Set("loop", DynValue.NewBoolean(clip.isLooping)); list.Set(++i, DynValue.NewTable(item));
                }
            return DynValue.NewTable(list);
        }
        private static DynValue Done(Action action) { action(); return DynValue.Nil; }

        private sealed class AnimatorHandle : IDisposable
        {
            private readonly AnimationBindings owner;
            internal readonly EntityRecord Entity;
            internal readonly Animator Native;
            private readonly ResourceScope.Registration registration;
            private readonly EntityId nativeId;
            private ResourceScope controllerScope;
            private AnimatorOverrideController overrides;
            private RuntimeAnimatorController original;
            private bool disposed;
            private bool loading;
            internal DynValue Handle;
            internal bool Alive => !disposed && Entity.Alive && Native != null;
            private bool Protected => Native.GetComponentInParent<UltimateCharacterLocomotion>(true) != null;

            internal AnimatorHandle(AnimationBindings owner, EntityRecord entity, Animator animator)
            {
                this.owner = owner; Entity = entity; Native = animator; nativeId = animator.GetEntityId();
                original = animator.runtimeAnimatorController;
                registration = entity.Scope.Track(this);
                try { Register(); }
                catch { Dispose(); throw; }
            }
            private void CheckWrite(bool generic)
            {
                Horizen.Networking.NetworkAuthority.RequireScriptMutation(Entity);
                if (generic && Native.hasBoundPlayables && Native.runtimeAnimatorController == null) throw new InvalidOperationException("Close the custom Playables graph before mutating the Animator.");
                if (generic && Protected) throw new InvalidOperationException("Use UCC character presentation/locomotion controls; direct graph and root-motion mutation is unsafe.");
#if ULTIMATE_CHARACTER_CONTROLLER_MULTIPLAYER
                var locomotion = Native.GetComponentInParent<UltimateCharacterLocomotion>(true);
                if (locomotion != null && locomotion.NetworkInfo != null) throw new InvalidOperationException("Network authority adapter is not installed.");
#endif
            }
            private void Register()
            {
                var script = owner.script; var table = new Table(script); Handle = DynValue.NewTable(table);
                void Method(string name, int min, int max, Func<CallbackArguments, DynValue> callback, bool write = false, bool generic = false)
                {
                    Bind(table, name, min + 1, max + 1, a =>
                    {
                        if (a[0].Type != DataType.Table || a[0].Table != table || !Alive) throw new ScriptRuntimeException("Invalid animator handle.");
                        if (write) CheckWrite(generic);
                        return callback(a);
                    });
                }
                Bind(table, "isAlive", 1, 1, a => DynValue.NewBoolean(a[0].Type == DataType.Table && a[0].Table == table && Alive));
                Method("getParameters", 0, 0, a => Parameters(script, Native));
                Method("getParameter", 1, 1, a => ReadParameter(Native, String(a[1])));
                Method("setParameter", 2, 2, a => Done(() => WriteParameter(Native, String(a[1]), a[2], Protected)), true);
                Method("trigger", 1, 1, a => Done(() => Trigger(Native, String(a[1]), false, Protected)), true);
                Method("resetTrigger", 1, 1, a => Done(() => Trigger(Native, String(a[1]), true, Protected)), true);
                Method("getLayers", 0, 0, a => Layers(script, Native));
                Method("getState", 0, 1, a => State(script, Native, a.Count == 2 ? Layer(Native, a[1]) : 0));
                Method("getNextState", 0, 1, a => State(script, Native, a.Count == 2 ? Layer(Native, a[1]) : 0, true));
                Method("getClips", 0, 0, a => Clips(script, Native));
                Method("getSpeed", 0, 0, a => DynValue.NewNumber(Native.speed));
                Method("setSpeed", 1, 1, a => Done(() => Native.speed = StageNineValues.Positive(a[1], 100, true)), true, true);
                Method("setLayerWeight", 2, 2, a => Done(() => Native.SetLayerWeight(Layer(Native, a[1]), StageNineValues.Positive(a[2], 1, true))), true, true);
                Method("setRootMotion", 1, 1, a => Done(() => Native.applyRootMotion = Boolean(a[1])), true, true);
                Method("play", 1, 3, a => Done(() => { var layer = a.Count > 2 ? Layer(Native, a[2]) : 0; var hash = Animator.StringToHash(String(a[1])); if (!Native.HasState(layer, hash)) throw new ArgumentException("Unknown animator state."); Native.Play(hash, layer, a.Count == 4 ? StageNineValues.Positive(a[3], 10000, true) : 0); }), true, true);
                Method("crossFade", 2, 4, a => Done(() => { var layer = a.Count > 3 ? Layer(Native, a[3]) : 0; var hash = Animator.StringToHash(String(a[1])); if (!Native.HasState(layer, hash)) throw new ArgumentException("Unknown animator state."); Native.CrossFadeInFixedTime(hash, StageNineValues.Positive(a[2], 1000, true), layer, a.Count == 5 ? StageNineValues.Positive(a[4], 10000, true) : 0); }), true, true);
                Method("setController", 1, 1, a => ReplaceController(String(a[1])), true, true);
                Method("overrideClip", 2, 2, a => OverrideClip(String(a[1]), String(a[2])), true, true);
                Method("resetController", 0, 0, a => Done(() => { if (loading) throw new InvalidOperationException("Animation load pending."); Reset(); }), true, true);
            }

            private void CheckOwned()
            {
                if (!Entity.Owned || Protected) throw new InvalidOperationException("Addressable controller changes require a non-UCC engine-owned entity.");
                if (loading) throw new InvalidOperationException("Animation load pending.");
            }
            private DynValue ReplaceController(string address)
            {
                CheckOwned(); loading = true;
                var stage = Entity.Scope.CreateChild("animation-controller-load");
                try
                {
                    var load = owner.assets.Load(address, "animatorController", stage);
                    return owner.scheduler.Token(owner.scheduler.CreateOperation(stage, operation =>
                    {
                        if (!Alive) throw new InvalidOperationException("Animator is gone.");
                        CheckWrite(true);
                        if (!load.IsDone) return;
                        if (load.Error != null) throw new InvalidOperationException(load.Error);
                        var lease = owner.assets.Resolve(load.Result);
                        var next = Entity.Scope.CreateChild("animation-controller");
                        try
                        {
                            lease.TransferTo(next);
                            Native.runtimeAnimatorController = (RuntimeAnimatorController)lease.Value;
                        }
                        catch { next.Dispose(); throw; }
                        var previous = controllerScope; var oldOverrides = overrides;
                        controllerScope = next; overrides = null;
                        if (oldOverrides != null) EntityService.DestroyObject(oldOverrides);
                        previous?.Dispose(); operation.Complete(DynValue.True);
                    }, () => { loading = false; stage.Dispose(); }));
                }
                catch { loading = false; stage.Dispose(); throw; }
            }
            private DynValue OverrideClip(string name, string address)
            {
                CheckOwned();
                if (Native.runtimeAnimatorController == null) throw new InvalidOperationException("Animator has no controller.");
                loading = true;
                var stage = Entity.Scope.CreateChild("animation-clip-load");
                try
                {
                    var load = owner.assets.Load(address, "animationClip", stage);
                    return owner.scheduler.Token(owner.scheduler.CreateOperation(stage, operation =>
                    {
                        if (!Alive) throw new InvalidOperationException("Animator is gone.");
                        CheckWrite(true);
                        if (!load.IsDone) return;
                        if (load.Error != null) throw new InvalidOperationException(load.Error);
                        var lease = owner.assets.Resolve(load.Result);
                        var created = overrides == null;
                        var controller = created ? new AnimatorOverrideController(Native.runtimeAnimatorController) : overrides;
                        try
                        {
                            var list = new List<KeyValuePair<AnimationClip, AnimationClip>>(); controller.GetOverrides(list);
                            var matches = list.Where(pair => pair.Key.name == name).ToArray();
                            if (matches.Length != 1) throw new ArgumentException("Expected one original clip with that name.");
                            controller[matches[0].Key] = (AnimationClip)lease.Value;
                            controllerScope ??= Entity.Scope.CreateChild("animation-overrides");
                            lease.TransferTo(controllerScope);
                            if (created) { Native.runtimeAnimatorController = controller; overrides = controller; }
                            operation.Complete(DynValue.True);
                        }
                        catch { if (created) EntityService.DestroyObject(controller); throw; }
                    }, () => { loading = false; stage.Dispose(); }));
                }
                catch { loading = false; stage.Dispose(); throw; }
            }
            private void Reset()
            {
                if (Native != null) Native.runtimeAnimatorController = original;
                if (overrides != null) EntityService.DestroyObject(overrides);
                overrides = null; controllerScope?.Dispose(); controllerScope = null;
            }
            public void Dispose()
            {
                if (disposed) return;
                disposed = true; registration.Dispose();
                if (controllerScope != null || overrides != null) Reset();
                if (owner.handles.TryGetValue(nativeId, out var value) && value == this) owner.handles.Remove(nativeId);
            }
        }
    }
}
