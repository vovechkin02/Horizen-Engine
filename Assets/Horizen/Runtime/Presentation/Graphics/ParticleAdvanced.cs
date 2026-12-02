using System.Collections.Generic;
using System.Linq;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Presentation.Graphics
{
    /// <summary>Configures bounded particle curves, gradients, bursts, trails and world collision.</summary>
    internal static class ParticleAdvanced
    {
        internal static void Configure(ParticleSystem native, Table options)
        {
            Keys(options, "bursts", "sizeCurve", "colorGradient", "trails", "collision");
            if (native.isPlaying || native.isPaused) throw new ScriptRuntimeException("Stop particles before configuring advanced modules.");
            ParticleSystem.Burst[] bursts = null;
            if (!options.Get("bursts").IsNil())
            {
                var values = Dense(options.Get("bursts"), 0, 32);
                bursts = new ParticleSystem.Burst[values.Length];
                var previous = -1f;
                for (var i = 0; i < bursts.Length; i++)
                {
                    var row = Table(values.Get(i + 1)); Keys(row, "time", "count", "cycles", "interval", "probability");
                    var time = Range(row.Get("time"), 0, native.main.duration);
                    if (time < previous) throw new ScriptRuntimeException("Burst times must be sorted.");
                    previous = time;
                    var count = Int(row.Get("count"), 1, 10000);
                    var cycles = row.Get("cycles").IsNil() ? 1 : Int(row.Get("cycles"), 1, 32);
                    var interval = Optional(row, "interval", 0.1f, 0.01f, 600);
                    if (time + interval * (cycles - 1) > native.main.duration) throw new ScriptRuntimeException("Burst cycles exceed duration.");
                    bursts[i] = new ParticleSystem.Burst(time, (short)count, (short)count, cycles, interval) { probability = Optional(row, "probability", 1, 0, 1) };
                }
            }
            var curve = options.Get("sizeCurve").IsNil() ? null : Curve(options.Get("sizeCurve"));
            var gradient = options.Get("colorGradient").IsNil() ? null : GradientValue(options.Get("colorGradient"));
            bool? trailEnabled = null, collisionEnabled = null;
            float trailRatio = 1, trailLifetime = 0.5f, bounce = 0.5f, dampen = 0;
            int mask = -1;
            if (!options.Get("trails").IsNil())
            {
                var row = Table(options.Get("trails")); Keys(row, "enabled", "ratio", "lifetime");
                trailEnabled = OptionalBool(row, "enabled", true);
                trailRatio = Optional(row, "ratio", 1, 0, 1); trailLifetime = Optional(row, "lifetime", 0.5f, 0, 10);
            }
            if (!options.Get("collision").IsNil())
            {
                var row = Table(options.Get("collision")); Keys(row, "enabled", "mask", "bounce", "dampen");
                collisionEnabled = OptionalBool(row, "enabled", true);
                mask = row.Get("mask").IsNil() ? -1 : Int(row.Get("mask"), int.MinValue, int.MaxValue);
                bounce = Optional(row, "bounce", 0.5f, 0, 1); dampen = Optional(row, "dampen", 0, 0, 1);
            }
            if (bursts != null) { var emission = native.emission; emission.SetBursts(bursts); if (bursts.Length > 0) emission.enabled = true; }
            if (curve != null) { var size = native.sizeOverLifetime; size.separateAxes = false; size.size = new ParticleSystem.MinMaxCurve(1, curve); size.enabled = true; }
            if (gradient != null) { var color = native.colorOverLifetime; color.color = new ParticleSystem.MinMaxGradient(gradient); color.enabled = true; }
            if (trailEnabled.HasValue) { var trails = native.trails; trails.ratio = trailRatio; trails.lifetime = trailLifetime; trails.enabled = trailEnabled.Value; }
            if (collisionEnabled.HasValue)
            {
                var collision = native.collision; collision.type = ParticleSystemCollisionType.World;
                collision.mode = ParticleSystemCollisionMode.Collision3D; collision.collidesWith = mask;
                collision.bounce = bounce; collision.dampen = dampen; collision.enabled = collisionEnabled.Value;
            }
        }

        private static Table Dense(DynValue value, int minimum, int maximum)
        {
            var table = Table(value);
            if (table.MetaTable != null || table.Length < minimum || table.Length > maximum || table.Pairs.Count() != table.Length)
                throw new ScriptRuntimeException("Expected a bounded dense array.");
            return table;
        }
        private static AnimationCurve Curve(DynValue value)
        {
            var values = Dense(value, 2, 16); var keys = new Keyframe[values.Length]; var previous = -1f;
            for (var i = 0; i < keys.Length; i++)
            {
                var row = Table(values.Get(i + 1)); Keys(row, "time", "value");
                var time = Range(row.Get("time"), 0, 1);
                if (time <= previous) throw new ScriptRuntimeException("Curve times must strictly increase.");
                previous = time; keys[i] = new Keyframe(time, Range(row.Get("value"), 0, 10));
            }
            return new AnimationCurve(keys);
        }
        private static Gradient GradientValue(DynValue value)
        {
            var values = Dense(value, 2, 8);
            var colors = new List<GradientColorKey>(); var alphas = new List<GradientAlphaKey>(); var previous = -1f;
            for (var i = 1; i <= values.Length; i++)
            {
                var row = Table(values.Get(i)); Keys(row, "time", "color");
                var time = Range(row.Get("time"), 0, 1);
                if (time <= previous) throw new ScriptRuntimeException("Gradient times must strictly increase.");
                previous = time; var color = ParseColor(row.Get("color"));
                colors.Add(new GradientColorKey(color, time)); alphas.Add(new GradientAlphaKey(color.a, time));
            }
            var gradient = new Gradient(); gradient.SetKeys(colors.ToArray(), alphas.ToArray()); return gradient;
        }
    }
}
