using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Assets;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Networking;
using Horizen.Presentation;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay.Animation
{
    /// <summary>Native animation clip mixers and authored PlayableAsset directors with explicit lifetime and binding rules.</summary>
    internal sealed partial class PlayableService
    {
        private readonly Script script;
        private readonly EntityService entities;
        private readonly PresentationResources resources;
        private readonly HashSet<Animator> mixers = new HashSet<Animator>();
        private readonly HashSet<Animator> avatars = new HashSet<Animator>();
        private readonly HashSet<EntityRecord> directors = new HashSet<EntityRecord>();
        internal PlayableService(Script script, EntityService entities, AssetService assets, LuaScheduler scheduler, Func<CallbackArguments, int, ResourceScope> scope)
        {
            this.script = script; this.entities = entities;
            resources = new PresentationResources(script, assets, scheduler, scope);
        }
        internal void Register()
        {
            var animation = Table(script.Globals.Get("Animation"));
            Bind(animation, "bindAvatar", 2, 3, a => AvatarBinding(entities.Resolve(a[0]), String(a[1]), a.Count == 3 ? String(a[2]) : "."));
            Bind(animation, "createStateGraph", 2, 2, a => StateMachine(entities.Resolve(a[0]), Table(a[1])));
            Bind(animation, "createMixer", 2, 2, a => Mixer(entities.Resolve(a[0]), Table(a[1])));
            var timeline = resources.Module("Timeline");
            RegisterTimelineAuthoring(timeline);
            Bind(timeline, "create", 2, 2, a => Director(entities.Resolve(a[0]), String(a[1])));
        }
        private static void Check(EntityRecord entity)
        {
            if (!Application.isPlaying || !entity.Alive || !entity.Owned) throw new InvalidOperationException("Expected an owned entity in Play Mode.");
            NetworkAuthority.RequireScriptMutation(entity);
            if (entity.Object.GetComponentInParent<UltimateCharacterLocomotion>(true) != null || entity.Object.GetComponentInChildren<UltimateCharacterLocomotion>(true) != null)
                throw new InvalidOperationException("Use native UCC animation controls.");
        }
        /// <summary>Assigns an authored Avatar for Unity's native humanoid retargeting.</summary>
        private DynValue AvatarBinding(EntityRecord entity, string address, string path)
        {
            Check(entity);
            var transform = path == "." ? entity.Object.transform : entity.Object.transform.Find(path);
            var animator = transform == null ? null : transform.GetComponent<Animator>();
            if (animator == null || animator.hasBoundPlayables || avatars.Contains(animator)) throw new InvalidOperationException("Expected an available Animator.");
            return resources.Load(entity.Scope, "animation-avatar", new[] { (address, "avatar") }, (lifetime, values) =>
            {
                Check(entity);
                if (!(values[0] is Avatar avatar) || !avatar.isValid || animator == null || animator.hasBoundPlayables || !avatars.Add(animator)) throw new InvalidOperationException("Expected a valid Avatar and available Animator.");
                var original = animator.avatar;
                lifetime.Track(new Lifetime(() =>
                {
                    if (animator != null && animator.avatar == avatar)
                    {
                        // Keep the lease alive while a mixer is using this avatar; the owning entity closes it in reverse order.
                        animator.avatar = original;
                    }
                    avatars.Remove(animator);
                }));
                animator.avatar = avatar;
                var table = new Table(script);
                Bind(table, "isHuman", 1, 1, a =>
                {
                    if (a[0].Type != DataType.Table || a[0].Table != table || lifetime.IsDisposed || animator == null) throw new InvalidOperationException("Invalid Avatar binding.");
                    return DynValue.NewBoolean(avatar.isHuman);
                });
                Bind(table, "close", 1, 1, a =>
                {
                    if (a[0].Type != DataType.Table || a[0].Table != table || lifetime.IsDisposed || animator == null || animator.hasBoundPlayables) throw new InvalidOperationException("Close animation playables before releasing the Avatar.");
                    Check(entity); lifetime.CloseFromScript(); return DynValue.Nil;
                });
                return DynValue.NewTable(table);
            });
        }

        private DynValue Mixer(EntityRecord entity, Table options)
        {
            Check(entity);
            PresentationResources.Keys(options, "path", "clips", "manual");
            var path = options.Get("path").IsNil() ? "." : String(options.Get("path"));
            var target = path == "." ? entity.Object.transform : entity.Object.transform.Find(path);
            var animator = target == null ? null : target.GetComponent<Animator>();
            if (animator == null || animator.runtimeAnimatorController != null || animator.hasBoundPlayables || mixers.Contains(animator)) throw new InvalidOperationException("Mixer requires an Animator with no controller or bound Playables.");
            var clips = Table(options.Get("clips"));
            if (clips.MetaTable != null || clips.Length < 1 || clips.Length > 16 || clips.Pairs.Count() != clips.Length) throw new ArgumentException("Expected 1–16 clip addresses.");
            var requests = new List<(string Address, string Type)>();
            for (var i = 1; i <= clips.Length; i++) requests.Add((String(clips.Get(i)), "animationClip"));
            var manual = PresentationResources.OptionalBool(options, "manual", false);
            return resources.Load(entity.Scope, "animation-mixer", requests, (lifetime, values) =>
            {
                Check(entity);
                if (animator == null || animator.runtimeAnimatorController != null || animator.hasBoundPlayables || !mixers.Add(animator)) throw new InvalidOperationException("Animator became unavailable.");
                var graph = PlayableGraph.Create("Horizen Clip Mixer");
                var state = new Lifetime(() => { if (graph.IsValid()) graph.Destroy(); mixers.Remove(animator); });
                lifetime.Track(state);
                graph.SetTimeUpdateMode(manual ? DirectorUpdateMode.Manual : DirectorUpdateMode.GameTime);
                var mixer = AnimationMixerPlayable.Create(graph, values.Length);
                var inputs = new AnimationClipPlayable[values.Length];
                for (var i = 0; i < values.Length; i++)
                {
                    if (!(values[i] is AnimationClip clip) || clip.legacy) throw new ArgumentException("Expected a nonlegacy animation clip.");
                    inputs[i] = AnimationClipPlayable.Create(graph, clip);
                    inputs[i].SetApplyFootIK(false); inputs[i].SetApplyPlayableIK(false);
                    graph.Connect(inputs[i], 0, mixer, i); mixer.SetInputWeight(i, i == 0 ? 1 : 0);
                }
                var output = AnimationPlayableOutput.Create(graph, "Animation", animator); output.SetSourcePlayable(mixer);
                var table = new Table(script);
                void Method(string name, int count, Func<CallbackArguments, DynValue> run) => Bind(table, name, count + 1, count + 1, a =>
                {
                    if (a[0].Type != DataType.Table || a[0].Table != table || lifetime.IsDisposed || !graph.IsValid() || animator == null) throw new InvalidOperationException("Invalid animation mixer.");
                    Check(entity);
                    if (!name.StartsWith("get", StringComparison.Ordinal) && !name.StartsWith("is", StringComparison.Ordinal)) ExecutionPolicy.RequireOwnership(lifetime);
                    return run(a);
                });
                int Index(DynValue value) => StageNineValues.Integer(value, 0, inputs.Length - 1);
                DynValue Done(Action action) { action(); return DynValue.Nil; }
                Method("play", 0, a => Done(graph.Play));
                Method("pause", 0, a => Done(graph.Stop));
                Method("isPlaying", 0, a => DynValue.NewBoolean(graph.IsPlaying()));
                Method("setWeight", 2, a => Done(() => mixer.SetInputWeight(Index(a[1]), PresentationResources.Range(a[2], 0, 1))));
                Method("getWeight", 1, a => DynValue.NewNumber(mixer.GetInputWeight(Index(a[1]))));
                Method("setTime", 2, a => Done(() => inputs[Index(a[1])].SetTime(PresentationResources.Range(a[2], 0, 86400))));
                Method("getTime", 1, a => DynValue.NewNumber(inputs[Index(a[1])].GetTime()));
                Method("setSpeed", 2, a => Done(() => inputs[Index(a[1])].SetSpeed(PresentationResources.Range(a[2], -16, 16))));
                Method("evaluate", 1, a => Done(() => { if (!manual) throw new InvalidOperationException("Manual mixer required."); graph.Evaluate(PresentationResources.Range(a[1], 0, 0.1f)); }));
                Method("close", 0, a => Done(lifetime.CloseFromScript));
                return DynValue.NewTable(table);
            });
        }

        private DynValue Director(EntityRecord entity, string address)
        {
            Check(entity);
            if (directors.Contains(entity) || entity.Object.GetComponent<PlayableDirector>() != null) throw new InvalidOperationException("Entity already has a director.");
            return resources.Load(entity.Scope, "timeline", new[] { (address, "playableAsset") }, (lifetime, values) =>
            {
                Check(entity);
                if (!(values[0] is PlayableAsset asset)) throw new InvalidOperationException("Expected a PlayableAsset.");
                return OpenDirector(entity, lifetime, asset, null);
            });
        }

        private DynValue OpenDirector(EntityRecord entity, ResourceScope lifetime, PlayableAsset asset, MarkerSpec[] markers)
        {
            Check(entity);
            if (entity.Object.GetComponent<PlayableDirector>() != null || !directors.Add(entity)) throw new InvalidOperationException("Expected an available PlayableAsset director.");
            var director = entity.Object.AddComponent<PlayableDirector>();
            lifetime.Track(new Lifetime(() => { if (director != null) { director.Stop(); director.playableAsset = null; EntityService.DestroyObject(director); } directors.Remove(entity); }));
            director.playOnAwake = false; director.playableAsset = asset; director.timeUpdateMode = DirectorUpdateMode.Manual;
            var outputs = asset.outputs.Take(65).ToArray();
            if (outputs.Length > 64) throw new InvalidOperationException("Timeline output capacity exceeded.");
            var bindings = new Dictionary<int, EntityRecord>();
            var bindingRegistrations = new Dictionary<int, ResourceScope.Registration>();
            lifetime.Track(new Lifetime(() => { foreach (var registration in bindingRegistrations.Values) registration.Dispose(); bindingRegistrations.Clear(); }));
            var table = new Table(script);
            void Method(string name, int count, Func<CallbackArguments, DynValue> run) => Bind(table, name, count + 1, count + 1, a =>
            {
                if (a[0].Type != DataType.Table || a[0].Table != table || lifetime.IsDisposed || director == null) throw new InvalidOperationException("Invalid Timeline handle.");
                Check(entity);
                if (!name.StartsWith("get", StringComparison.Ordinal) && !name.StartsWith("is", StringComparison.Ordinal)) ExecutionPolicy.RequireOwnership(lifetime);
                return run(a);
            });
            void CheckBindings() { foreach (var target in bindings.Values) Check(target); }
            DynValue Done(Action action) { action(); return DynValue.Nil; }
            int Index(DynValue value) => StageNineValues.Integer(value, 0, outputs.Length - 1);
            Method("getOutputs", 0, a =>
            {
                var list = new Table(script);
                for (var i = 0; i < outputs.Length; i++)
                {
                    var row = new Table(script); row.Set("index", DynValue.NewNumber(i)); row.Set("name", DynValue.NewString(outputs[i].streamName)); row.Set("type", DynValue.NewString(outputs[i].outputTargetType?.Name ?? "")); list.Set(i + 1, DynValue.NewTable(row));
                }
                return DynValue.NewTable(list);
            });
            Method("bind", 2, a => Done(() =>
            {
                if (director.state == PlayState.Playing || director.playableGraph.IsValid()) throw new InvalidOperationException("Stop Timeline before changing bindings.");
                var index = Index(a[1]); var target = entities.Resolve(a[2]); Check(target); ExecutionPolicy.RequireOwnership(target.Scope);
                var output = outputs[index]; var type = output.outputTargetType;
                if (output.sourceObject == null) throw new InvalidOperationException("Output has no binding key.");
                UnityEngine.Object value;
                if (type == typeof(GameObject)) value = target.Object;
                else if (type == typeof(Animator) || type == typeof(AudioSource)) value = target.Object.GetComponent(type);
                else throw new NotSupportedException("Unsupported Timeline binding type.");
                if (value == null) throw new InvalidOperationException("Binding target component missing.");
                director.SetGenericBinding(output.sourceObject, value);
                if (bindingRegistrations.TryGetValue(index, out var old)) old.Dispose();
                bindings[index] = target;
                if (target != entity) bindingRegistrations[index] = target.Scope.TrackDependency(new Lifetime(() => { if (director != null) director.Stop(); }));
                else bindingRegistrations.Remove(index);
            }));
            var references = new Dictionary<string, EntityRecord>(StringComparer.Ordinal);
            var referenceRegistrations = new Dictionary<string, ResourceScope.Registration>(StringComparer.Ordinal);
            lifetime.Track(new Lifetime(() => { foreach (var registration in referenceRegistrations.Values) registration.Dispose(); referenceRegistrations.Clear(); }));
            Method("bindReference", 3, a => Done(() =>
            {
                if (director.playableGraph.IsValid()) throw new InvalidOperationException("Stop Timeline before changing exposed references.");
                var name = PresentationResources.Text(a[1], 128);
                if (string.IsNullOrWhiteSpace(name) || (!references.ContainsKey(name) && references.Count >= 64)) throw new ArgumentException("Invalid reference name or capacity exceeded.");
                var target = entities.Resolve(a[2]); Check(target); ExecutionPolicy.RequireOwnership(target.Scope);
                UnityEngine.Object value = String(a[3]) switch
                {
                    "entity" => target.Object,
                    "transform" => target.Object.transform,
                    "animator" => target.Object.GetComponent<Animator>(),
                    "audioSource" => target.Object.GetComponent<AudioSource>(),
                    _ => throw new ArgumentException("Unsupported exposed reference type.")
                };
                if (value == null) throw new ArgumentException("Reference target component missing.");
                director.SetReferenceValue(new PropertyName(name), value);
                if (referenceRegistrations.TryGetValue(name, out var old)) old.Dispose();
                references[name] = target;
                referenceRegistrations[name] = target.Scope.TrackDependency(new Lifetime(() => { if (director != null) { director.Stop(); director.ClearReferenceValue(new PropertyName(name)); } }));
            }));
            Method("clearReference", 1, a => Done(() =>
            {
                if (director.playableGraph.IsValid()) throw new InvalidOperationException("Stop Timeline before clearing references.");
                var name = PresentationResources.Text(a[1], 128);
                director.ClearReferenceValue(new PropertyName(name)); references.Remove(name);
                if (referenceRegistrations.TryGetValue(name, out var registration)) { registration.Dispose(); referenceRegistrations.Remove(name); }
            }));
            void CheckReferences() { foreach (var target in references.Values) Check(target); }
            Method("play", 0, a => Done(() => { CheckBindings(); CheckReferences(); director.Play(); }));
            Method("pause", 0, a => Done(director.Pause));
            Method("resume", 0, a => Done(() => { CheckBindings(); CheckReferences(); director.Resume(); }));
            Method("stop", 0, a => Done(director.Stop));
            Method("getTime", 0, a => DynValue.NewNumber(director.time));
            Method("getDuration", 0, a => DynValue.NewNumber(director.duration));
            Method("getState", 0, a => DynValue.NewString(director.state.ToString()));
            Method("seek", 1, a => Done(() => { CheckBindings(); CheckReferences(); director.time = PresentationResources.Range(a[1], 0, 86400); director.Evaluate(); }));
            Method("evaluate", 1, a => Done(() =>
            {
                CheckBindings(); CheckReferences();
                var previous = director.time;
                director.time += PresentationResources.Range(a[1], 0, 0.1f); director.Evaluate();
                if (markers != null) foreach (var marker in markers)
                {
                    if (marker.Time <= previous || marker.Time > director.time) continue;
                    var payload = new Table(script); payload.Set("entity", entity.Handle); payload.Set("name", DynValue.NewString(marker.Name)); payload.Set("time", DynValue.NewNumber(marker.Time));
                    entities.Events.Emit("global:timeline.marker", DynValue.NewTable(payload));
                }
            }));
            Method("close", 0, a => Done(lifetime.CloseFromScript));
            return DynValue.NewTable(table);
        }
        private sealed class Lifetime : IDisposable
        {
            private Action close;
            internal Lifetime(Action close) { this.close = close; }
            public void Dispose() { var callback = close; close = null; callback?.Invoke(); }
        }
    }
}
