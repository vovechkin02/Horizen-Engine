using System;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Presentation.Graphics
{
    /// <summary>Validates common native particle modules before applying changes.</summary>
    internal static class ParticleConfiguration
    {
        internal static void Configure(ParticleSystem native, Table options)
        {
            Keys(options, "duration", "loop", "lifetime", "speed", "size", "maxParticles", "gravity", "simulationSpace", "rate", "shape", "radius", "angle", "noise", "noiseStrength", "velocity", "color");
            if (native.isPlaying || native.isPaused) throw new ScriptRuntimeException("Stop the particle system before configuring modules.");
            var main = native.main; var emission = native.emission; var shape = native.shape; var noise = native.noise; var velocity = native.velocityOverLifetime;
            var duration = Optional(options, "duration", main.duration, 0.01f, 600);
            var loop = OptionalBool(options, "loop", main.loop);
            var lifetime = Optional(options, "lifetime", main.startLifetime.constant, 0, 600);
            var speed = Optional(options, "speed", main.startSpeed.constant, -1000, 1000);
            var size = Optional(options, "size", main.startSize.constant, 0, 1000);
            var max = options.Get("maxParticles").IsNil() ? main.maxParticles : Int(options.Get("maxParticles"), 1, 10000);
            var gravity = Optional(options, "gravity", main.gravityModifier.constant, -10, 10);
            var space = main.simulationSpace;
            if (!options.Get("simulationSpace").IsNil() && (!Enum.TryParse(String(options.Get("simulationSpace")), true, out space) || space == ParticleSystemSimulationSpace.Custom || !Enum.IsDefined(typeof(ParticleSystemSimulationSpace), space))) throw new ScriptRuntimeException("Invalid particle simulation space.");
            var rate = Optional(options, "rate", emission.rateOverTime.constant, 0, 10000);
            var radius = Optional(options, "radius", shape.radius, 0, 1000);
            var angle = Optional(options, "angle", shape.angle, 0, 90);
            var noiseEnabled = OptionalBool(options, "noise", noise.enabled);
            var strength = Optional(options, "noiseStrength", noise.strength.constant, 0, 1000);
            var shapeType = shape.shapeType;
            var shapeValue = options.Get("shape");
            if (!shapeValue.IsNil())
            {
                var name = String(shapeValue);
                if (name != "Sphere" && name != "Cone" && name != "Box" && name != "Hemisphere") throw new ScriptRuntimeException("Unsupported particle shape.");
                shapeType = (ParticleSystemShapeType)Enum.Parse(typeof(ParticleSystemShapeType), name);
            }
            var vectorValue = options.Get("velocity");
            var vector = vectorValue.IsNil() ? Vector3.zero : Vector(vectorValue);
            if (Mathf.Abs(vector.x) > 1000 || Mathf.Abs(vector.y) > 1000 || Mathf.Abs(vector.z) > 1000) throw new ScriptRuntimeException("Particle velocity exceeds limits.");
            var colorValue = options.Get("color"); var color = colorValue.IsNil() ? Color.white : ParseColor(colorValue);
            // Only touch supplied options; preserve authored curves and gradients for unspecified fields.
            bool Has(string name) => !options.Get(name).IsNil();
            if (Has("duration")) main.duration = duration;
            if (Has("loop")) main.loop = loop;
            if (Has("lifetime")) main.startLifetime = lifetime;
            if (Has("speed")) main.startSpeed = speed;
            if (Has("size")) main.startSize = size;
            if (Has("maxParticles")) main.maxParticles = max;
            if (Has("gravity")) main.gravityModifier = gravity;
            if (Has("simulationSpace")) main.simulationSpace = space;
            if (Has("rate")) { emission.enabled = rate > 0; emission.rateOverTime = rate; }
            if (Has("shape")) { shape.enabled = true; shape.shapeType = shapeType; }
            if (Has("radius")) shape.radius = radius;
            if (Has("angle")) shape.angle = angle;
            if (Has("noise")) noise.enabled = noiseEnabled;
            if (Has("noiseStrength")) noise.strength = strength;
            if (Has("velocity")) { velocity.enabled = true; velocity.x = vector.x; velocity.y = vector.y; velocity.z = vector.z; }
            if (Has("color")) main.startColor = color;
        }
    }
}
