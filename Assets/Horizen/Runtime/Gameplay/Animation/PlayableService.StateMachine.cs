using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Presentation;
using MoonSharp.Interpreter;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Gameplay.Animation
{
    internal sealed partial class PlayableService
    {
        private sealed class StateSpec
        {
            internal string Name;
            internal int Asset;
            internal string BlendParameter;
            internal int[] BlendAssets;
            internal float[] Thresholds;
            internal float Speed;
            internal bool Loop;
        }

        private sealed class TransitionSpec
        {
            internal int From, To;
            internal string Parameter, Operator;
            internal DynValue Value;
            internal float MinimumTime, Blend;
        }

        private sealed class LayerSpec
        {
            internal StateSpec[] States;
            internal TransitionSpec[] Transitions;
            internal int Initial, Mask = -1;
            internal float Weight;
            internal bool Additive;
        }

        private sealed class LayerRuntime
        {
            internal LayerSpec Spec;
            internal AnimationMixerPlayable Mixer;
            internal AnimationClipPlayable[][] Clips;
            internal AnimationMixerPlayable[] BlendMixers;
            internal double[][] Lengths, Times;
            internal int Current, Previous = -1;
            internal double Elapsed, BlendElapsed, BlendDuration;
        }

        private static Table Dense(DynValue value, int min, int max)
        {
            var table = Table(value);
            if (table.MetaTable != null || table.Length < min || table.Length > max || table.Pairs.Count() != table.Length) throw new ArgumentException("Expected a bounded dense array.");
            return table;
        }

        private static string StateName(DynValue value)
        {
            var name = Text(value, 64);
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("State or parameter name is empty.");
            return name;
        }

        /// <summary>Builds a bounded layered state graph using native Playables and explicit manual time.</summary>
        private DynValue StateMachine(EntityRecord entity, Table options)
        {
            Check(entity); ExecutionPolicy.RequireAllocation(entity.Scope);
            Keys(options, "path", "parameters", "layers");
            var path = options.Get("path").IsNil() ? "." : String(options.Get("path"));
            var target = path == "." ? entity.Object.transform : entity.Object.transform.Find(path);
            var animator = target == null ? null : target.GetComponent<Animator>();
            if (animator == null || animator.runtimeAnimatorController != null || animator.hasBoundPlayables || mixers.Contains(animator)) throw new InvalidOperationException("State graph requires an Animator without a controller or bound graph.");
            var parameters = new Dictionary<string, DynValue>(StringComparer.Ordinal);
            if (!options.Get("parameters").IsNil())
            {
                var data = Table(options.Get("parameters"));
                if (data.MetaTable != null || data.Pairs.Count() > 32) throw new ArgumentException("Invalid parameter table.");
                foreach (var pair in data.Pairs)
                {
                    var name = StateName(pair.Key);
                    if (pair.Value.Type == DataType.Number) Number(pair.Value);
                    else if (pair.Value.Type != DataType.Boolean) throw new ArgumentException("Parameters must be numbers or Booleans.");
                    parameters.Add(name, pair.Value);
                }
            }
            var requests = new List<(string Address, string Type)>();
            var layerRows = Dense(options.Get("layers"), 1, 4);
            var specs = new LayerSpec[layerRows.Length];
            for (var i = 0; i < specs.Length; i++)
            {
                var row = Table(layerRows.Get(i + 1)); Keys(row, "states", "initial", "transitions", "weight", "additive", "mask");
                var spec = new LayerSpec { Weight = Optional(row, "weight", 1, 0, 1), Additive = OptionalBool(row, "additive", false) };
                if (i == 0 && (spec.Weight != 1 || spec.Additive || !row.Get("mask").IsNil())) throw new ArgumentException("Base layer must be unmasked, nonadditive and full weight.");
                if (!row.Get("mask").IsNil()) { spec.Mask = requests.Count; requests.Add((String(row.Get("mask")), "avatarMask")); }
                var rows = Dense(row.Get("states"), 1, 16);
                spec.States = new StateSpec[rows.Length];
                var names = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var j = 0; j < rows.Length; j++)
                {
                    var state = Table(rows.Get(j + 1)); Keys(state, "name", "clip", "blend", "speed", "loop");
                    var name = StateName(state.Get("name"));
                    if (names.ContainsKey(name)) throw new ArgumentException("Duplicate animation state.");
                    names.Add(name, j);
                    var stateSpec = new StateSpec { Name = name, Asset = requests.Count, Speed = Optional(state, "speed", 1, 0, 8), Loop = OptionalBool(state, "loop", true) };
                    if (state.Get("blend").IsNil()) requests.Add((String(state.Get("clip")), "animationClip"));
                    else
                    {
                        if (!state.Get("clip").IsNil()) throw new ArgumentException("Choose a clip or a blend tree, not both.");
                        var blend = Table(state.Get("blend")); Keys(blend, "parameter", "children");
                        stateSpec.BlendParameter = StateName(blend.Get("parameter"));
                        if (!parameters.TryGetValue(stateSpec.BlendParameter, out var input) || input.Type != DataType.Number) throw new ArgumentException("Blend tree requires a numeric parameter.");
                        var children = Dense(blend.Get("children"), 2, 8);
                        stateSpec.BlendAssets = new int[children.Length]; stateSpec.Thresholds = new float[children.Length];
                        for (var k = 0; k < children.Length; k++)
                        {
                            var child = Table(children.Get(k + 1)); Keys(child, "clip", "threshold");
                            var threshold = Range(child.Get("threshold"), -100000, 100000);
                            if (k > 0 && threshold <= stateSpec.Thresholds[k - 1]) throw new ArgumentException("Blend thresholds must increase strictly.");
                            stateSpec.Thresholds[k] = threshold; stateSpec.BlendAssets[k] = requests.Count;
                            requests.Add((String(child.Get("clip")), "animationClip"));
                        }
                    }
                    if (requests.Count > 96) throw new ArgumentException("State graph asset request capacity exceeded.");
                    spec.States[j] = stateSpec;
                }
                if (!names.TryGetValue(StateName(row.Get("initial")), out spec.Initial)) throw new ArgumentException("Unknown initial animation state.");
                var transitions = row.Get("transitions").IsNil() ? new Table(script) : Dense(row.Get("transitions"), 0, 64);
                spec.Transitions = new TransitionSpec[transitions.Length];
                for (var j = 0; j < transitions.Length; j++)
                {
                    var item = Table(transitions.Get(j + 1)); Keys(item, "from", "to", "parameter", "operator", "value", "minTime", "duration");
                    if (!names.TryGetValue(StateName(item.Get("from")), out var from) || !names.TryGetValue(StateName(item.Get("to")), out var to) || from == to) throw new ArgumentException("Invalid animation transition endpoints.");
                    var parameter = StateName(item.Get("parameter")); var op = String(item.Get("operator")); var value = item.Get("value");
                    if (!parameters.TryGetValue(parameter, out var initial) || initial.Type != value.Type || !new[] { "eq", "ne", "gt", "ge", "lt", "le" }.Contains(op) || (initial.Type == DataType.Boolean && op != "eq" && op != "ne")) throw new ArgumentException("Invalid transition condition.");
                    if (value.Type == DataType.Number) Number(value);
                    spec.Transitions[j] = new TransitionSpec { From = from, To = to, Parameter = parameter, Operator = op, Value = value, MinimumTime = Optional(item, "minTime", 0, 0, 3600), Blend = Optional(item, "duration", 0.2f, 0, 10) };
                }
                specs[i] = spec;
            }
            return resources.Load(entity.Scope, "animation-state-graph", requests, (lifetime, values) =>
            {
                Check(entity);
                if (animator == null || animator.runtimeAnimatorController != null || animator.hasBoundPlayables || !mixers.Add(animator)) throw new InvalidOperationException("Animator became unavailable.");
                var graph = PlayableGraph.Create("Horizen State Graph");
                lifetime.Track(new Lifetime(() => { if (graph.IsValid()) graph.Destroy(); mixers.Remove(animator); }));
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var layers = AnimationLayerMixerPlayable.Create(graph, specs.Length);
                var runtime = new LayerRuntime[specs.Length];
                for (var i = 0; i < specs.Length; i++)
                {
                    var spec = specs[i];
                    var mixer = AnimationMixerPlayable.Create(graph, spec.States.Length);
                    var layer = new LayerRuntime { Spec = spec, Mixer = mixer, Current = spec.Initial,
                        Clips = new AnimationClipPlayable[spec.States.Length][], BlendMixers = new AnimationMixerPlayable[spec.States.Length],
                        Lengths = new double[spec.States.Length][], Times = new double[spec.States.Length][] };
                    for (var j = 0; j < spec.States.Length; j++)
                    {
                        var state = spec.States[j]; var indices = state.BlendAssets ?? new[] { state.Asset };
                        layer.Clips[j] = new AnimationClipPlayable[indices.Length]; layer.Lengths[j] = new double[indices.Length]; layer.Times[j] = new double[indices.Length];
                        if (state.BlendAssets != null)
                        {
                            layer.BlendMixers[j] = AnimationMixerPlayable.Create(graph, indices.Length);
                            graph.Connect(layer.BlendMixers[j], 0, mixer, j);
                        }
                        for (var k = 0; k < indices.Length; k++)
                        {
                            if (!(values[indices[k]] is AnimationClip clip) || clip.legacy || clip.length <= 0) throw new ArgumentException("Expected a nonlegacy animation clip with duration.");
                            var playable = AnimationClipPlayable.Create(graph, clip); playable.SetSpeed(0); playable.SetApplyFootIK(false); playable.SetApplyPlayableIK(false);
                            if (state.BlendAssets == null) graph.Connect(playable, 0, mixer, j);
                            else graph.Connect(playable, 0, layer.BlendMixers[j], k);
                            layer.Clips[j][k] = playable; layer.Lengths[j][k] = clip.length;
                        }
                        if (state.BlendAssets != null) ApplyBlend(layer, j, parameters);
                        mixer.SetInputWeight(j, j == layer.Current ? 1 : 0);
                    }
                    graph.Connect(mixer, 0, layers, i); layers.SetInputWeight(i, spec.Weight); layers.SetLayerAdditive((uint)i, spec.Additive);
                    if (spec.Mask >= 0)
                    {
                        if (!(values[spec.Mask] is AvatarMask mask)) throw new ArgumentException("Expected an AvatarMask.");
                        layers.SetLayerMaskFromAvatarMask((uint)i, mask);
                    }
                    runtime[i] = layer;
                }
                var output = AnimationPlayableOutput.Create(graph, "State Graph", animator); output.SetSourcePlayable(layers); graph.Play(); graph.Evaluate(0);
                var table = new Table(script);
                void Method(string name, int count, Func<CallbackArguments, DynValue> run) => Bind(table, name, count + 1, count + 1, a =>
                {
                    if (a[0].Type != DataType.Table || a[0].Table != table || lifetime.IsDisposed || !graph.IsValid() || animator == null || animator.runtimeAnimatorController != null) throw new InvalidOperationException("Invalid animation state graph.");
                    Check(entity); if (!name.StartsWith("get", StringComparison.Ordinal)) ExecutionPolicy.RequireOwnership(lifetime); return run(a);
                });
                int Index(DynValue value) => StageNineValues.Integer(value, 0, runtime.Length - 1);
                Method("setParameter", 2, a =>
                {
                    var key = StateName(a[1]);
                    if (!parameters.TryGetValue(key, out var prior) || prior.Type != a[2].Type) throw new ArgumentException("Parameter type mismatch.");
                    if (a[2].Type == DataType.Number) Number(a[2]); parameters[key] = a[2]; return DynValue.Nil;
                });
                Method("getParameter", 1, a => parameters.TryGetValue(StateName(a[1]), out var value) ? value : DynValue.Nil);
                Method("getState", 1, a => DynValue.NewString(runtime[Index(a[1])].Spec.States[runtime[Index(a[1])].Current].Name));
                Method("getBlendWeights", 1, a =>
                {
                    var layer = runtime[Index(a[1])]; var list = new Table(script); var state = layer.Spec.States[layer.Current];
                    if (state.BlendAssets == null) list.Set(1, DynValue.NewNumber(1));
                    else for (var i = 0; i < state.BlendAssets.Length; i++) list.Set(i + 1, DynValue.NewNumber(layer.BlendMixers[layer.Current].GetInputWeight(i)));
                    return DynValue.NewTable(list);
                });
                Method("getWeight", 1, a => DynValue.NewNumber(layers.GetInputWeight(Index(a[1]))));
                Method("setLayerWeight", 2, a => { var index = Index(a[1]); var weight = Range(a[2], 0, 1); if (index == 0 && weight != 1) throw new ArgumentException("Base layer weight must be one."); layers.SetInputWeight(index, weight); return DynValue.Nil; });
                Method("evaluate", 1, a =>
                {
                    var delta = Range(a[1], 0, 0.1f);
                    foreach (var layer in runtime) AdvanceLayer(layer, parameters, delta);
                    graph.Evaluate(0); return DynValue.Nil;
                });
                Method("close", 0, a => { lifetime.CloseFromScript(); return DynValue.Nil; });
                return DynValue.NewTable(table);
            });
        }

        private static void ApplyBlend(LayerRuntime layer, int index, Dictionary<string, DynValue> parameters)
        {
            var state = layer.Spec.States[index];
            var (lower, upper, weight) = BlendInterval(state.Thresholds, parameters[state.BlendParameter].Number);
            var mixer = layer.BlendMixers[index];
            for (var i = 0; i < state.Thresholds.Length; i++) mixer.SetInputWeight(i, i == lower ? 1 - weight : i == upper ? weight : 0);
        }

        /// <summary>Finds the two neighbouring samples of a validated strictly increasing 1D blend tree.</summary>
        internal static (int Lower, int Upper, float Weight) BlendInterval(float[] thresholds, double value)
        {
            if (value <= thresholds[0]) return (0, 0, 0);
            var last = thresholds.Length - 1;
            if (value >= thresholds[last]) return (last, last, 0);
            for (var i = 1; i <= last; i++)
                if (value <= thresholds[i]) return (i - 1, i, (float)((value - thresholds[i - 1]) / (thresholds[i] - thresholds[i - 1])));
            throw new InvalidOperationException("Invalid blend interval.");
        }

        private static bool Matches(TransitionSpec transition, DynValue actual)
        {
            if (actual.Type == DataType.Boolean) return transition.Operator == "eq" ? actual.Boolean == transition.Value.Boolean : actual.Boolean != transition.Value.Boolean;
            var a = actual.Number; var b = transition.Value.Number;
            return transition.Operator switch { "eq" => a == b, "ne" => a != b, "gt" => a > b, "ge" => a >= b, "lt" => a < b, "le" => a <= b, _ => false };
        }

        private static void AdvanceLayer(LayerRuntime layer, Dictionary<string, DynValue> parameters, float delta)
        {
            if (layer.Previous < 0)
            {
                var transition = layer.Spec.Transitions.FirstOrDefault(value => value.From == layer.Current && layer.Elapsed >= value.MinimumTime && Matches(value, parameters[value.Parameter]));
                if (transition != null)
                {
                    layer.Previous = layer.Current; layer.Current = transition.To; Array.Clear(layer.Times[layer.Current], 0, layer.Times[layer.Current].Length); layer.Elapsed = 0; layer.BlendElapsed = 0; layer.BlendDuration = transition.Blend;
                }
            }
            layer.Elapsed += delta;
            void Sample(int index)
            {
                var state = layer.Spec.States[index];
                if (state.BlendAssets != null) ApplyBlend(layer, index, parameters);
                for (var k = 0; k < layer.Clips[index].Length; k++)
                {
                    var time = layer.Times[index][k] + delta * state.Speed;
                    layer.Times[index][k] = state.Loop ? time % layer.Lengths[index][k] : Math.Min(time, layer.Lengths[index][k]);
                    layer.Clips[index][k].SetTime(layer.Times[index][k]);
                }
            }
            Sample(layer.Current);
            if (layer.Previous >= 0)
            {
                Sample(layer.Previous); layer.BlendElapsed += delta;
                var weight = layer.BlendDuration <= 0 ? 1 : Mathf.Clamp01((float)(layer.BlendElapsed / layer.BlendDuration));
                layer.Mixer.SetInputWeight(layer.Previous, 1 - weight); layer.Mixer.SetInputWeight(layer.Current, weight);
                if (weight >= 1) layer.Previous = -1;
            }
        }
    }
}
