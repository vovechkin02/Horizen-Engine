using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Horizen.Lifetimes;
using MoonSharp.Interpreter;
using UnityEngine;
using UnityEngine.Rendering;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Presentation.Graphics
{
    /// <summary>Optional render-pipeline volume adapter. Only fixed, typed profile parameters are exposed.</summary>
    internal sealed class GraphicsVolumes : IDisposable
    {
        private readonly PresentationResources resources;
        private readonly HashSet<ResourceScope> scopes = new HashSet<ResourceScope>();
        private static readonly Dictionary<string, (string Component, string Parameter, float Min, float Max)> Parameters = new Dictionary<string, (string, string, float, float)>(StringComparer.Ordinal)
        {
            ["bloomIntensity"] = ("Bloom", "intensity", 0, 100),
            ["bloomThreshold"] = ("Bloom", "threshold", 0, 100),
            ["exposure"] = ("ColorAdjustments", "postExposure", -10, 10),
            ["contrast"] = ("ColorAdjustments", "contrast", -100, 100),
            ["saturation"] = ("ColorAdjustments", "saturation", -100, 100),
            ["vignetteIntensity"] = ("Vignette", "intensity", 0, 1),
            ["chromaticAberration"] = ("ChromaticAberration", "intensity", 0, 1),
            ["filmGrain"] = ("FilmGrain", "intensity", 0, 1)
        };
        private static Type CoreType(string name) => Type.GetType("UnityEngine.Rendering." + name + ", Unity.RenderPipelines.Core.Runtime");
        internal GraphicsVolumes(PresentationResources resources) => this.resources = resources;

        internal void Register(Table graphics)
        {
            Bind(graphics, "supportsVolumes", 0, 0, a => DynValue.NewBoolean(GraphicsSettings.currentRenderPipeline != null && CoreType("Volume") != null && CoreType("VolumeProfile") != null));
            Bind(graphics, "openVolume", 2, 3, a => Open(String(a[0]), Table(a[1]), resources.Scope(a, 2)));
        }

        private DynValue Open(string address, Table options, ResourceScope owner)
        {
            Keys(options, "layer", "priority", "weight");
            var type = CoreType("Volume"); var profileType = CoreType("VolumeProfile");
            if (!Application.isPlaying || GraphicsSettings.currentRenderPipeline == null || type == null || profileType == null) throw new ScriptRuntimeException("An active compatible render pipeline is required.");
            var layer = options.Get("layer").IsNil() ? 0 : Int(options.Get("layer"), 0, 31);
            var priority = Optional(options, "priority", 0, -1000, 1000);
            var weight = Optional(options, "weight", 1, 0, 1);
            return resources.Load(owner, "post-process-volume", new[] { (address, "scriptableObject") }, (scope, assets) =>
            {
                if (scopes.Count >= 16 || !(assets[0] is ScriptableObject source) || source.GetType() != profileType) throw new ScriptRuntimeException("Invalid volume profile or capacity exceeded.");
                scopes.Add(scope); scope.Track(new Cleanup(() => scopes.Remove(scope)));
                var field = profileType.GetField("components", BindingFlags.Public | BindingFlags.Instance) ?? throw new InvalidOperationException("Unsupported volume profile API.");
                var original = field.GetValue(source) as IList ?? throw new InvalidOperationException("Missing profile components.");
                if (original.Count > 64) throw new ScriptRuntimeException("Volume profile capacity exceeded.");
                var clone = ScriptableObject.CreateInstance(profileType);
                scope.Track(new Cleanup(() => Destroy(clone)));
                var components = field.GetValue(clone) as IList ?? throw new InvalidOperationException("Missing private profile components.");
                if (ReferenceEquals(components, original)) throw new InvalidOperationException("Profile list is not private.");
                foreach (var component in original)
                {
                    if (!(component is ScriptableObject value)) throw new ScriptRuntimeException("Invalid profile component.");
                    var copy = UnityEngine.Object.Instantiate(value);
                    scope.Track(new Cleanup(() => Destroy(copy))); components.Add(copy);
                }
                var host = new GameObject("Horizen Post Process Volume"); host.SetActive(false); host.layer = layer;
                UnityEngine.Object.DontDestroyOnLoad(host);
                scope.Track(new Cleanup(() => { if (host != null) host.SetActive(false); Destroy(host); }));
                var volume = host.AddComponent(type);
                SetMember(volume, "isGlobal", true); SetMember(volume, "priority", priority); SetMember(volume, "weight", weight); SetMember(volume, "sharedProfile", clone);
                host.SetActive(true);
                var table = new Table(resources.Script);
                bool Alive() => !scope.IsDisposed && host != null && clone != null;
                void Method(string name, int min, int max, Func<CallbackArguments, DynValue> callback) => Bind(table, name, min + 1, max + 1, a =>
                {
                    if (a[0].Type != DataType.Table || a[0].Table != table || !Alive()) throw new ScriptRuntimeException("Expected this live volume.");
                    if (name != "close") ExecutionPolicy.RequireGlobalMutation("Graphics.volume." + name);
                    return callback(a);
                });
                Method("setWeight", 1, 1, a => { SetMember(volume, "weight", Range(a[1], 0, 1)); return DynValue.Nil; });
                Method("set", 2, 2, a =>
                {
                    if (!Parameters.TryGetValue(String(a[1]), out var spec)) throw new ScriptRuntimeException("Unsupported volume parameter.");
                    var number = Range(a[2], spec.Min, spec.Max);
                    foreach (var component in components)
                    {
                        // Restrict to the known URP volume components, not arbitrary user-defined members.
                        if (component.GetType().FullName != "UnityEngine.Rendering.Universal." + spec.Component || component.GetType().Assembly.GetName().Name != "Unity.RenderPipelines.Universal.Runtime") continue;
                        var parameter = component.GetType().GetField(spec.Parameter, BindingFlags.Public | BindingFlags.Instance)?.GetValue(component) ?? throw new ScriptRuntimeException("Volume parameter missing.");
                        var property = parameter.GetType().GetProperty("value", BindingFlags.Public | BindingFlags.Instance);
                        if (property == null || property.PropertyType != typeof(float) || !property.CanWrite) throw new ScriptRuntimeException("Unsupported volume parameter type.");
                        property.SetValue(parameter, number); SetMember(parameter, "overrideState", true);
                        return DynValue.NewNumber((float)property.GetValue(parameter));
                    }
                    throw new ScriptRuntimeException("Required component is not present in the authored profile.");
                });
                Bind(table, "isAlive", 1, 1, a => DynValue.NewBoolean(a[0].Type == DataType.Table && a[0].Table == table && Alive()));
                Method("close", 0, 0, a => { scope.CloseFromScript(); return DynValue.Nil; });
                return DynValue.NewTable(table);
            });
        }

        private static void SetMember(object target, string name, object value)
        {
            var type = target.GetType();
            var field = type.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (field != null && field.FieldType.IsAssignableFrom(value.GetType())) { field.SetValue(target, value); return; }
            var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property != null && property.CanWrite && property.PropertyType.IsAssignableFrom(value.GetType())) { property.SetValue(target, value); return; }
            throw new ScriptRuntimeException("Incompatible render pipeline API: " + name);
        }
        public void Dispose()
        {
            foreach (var scope in new List<ResourceScope>(scopes)) scope.Dispose();
        }
    }
}
