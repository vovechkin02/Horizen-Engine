using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Entities;
using Horizen.Assets;
using Horizen.Lifetimes;
using Horizen.Networking;
using MoonSharp.Interpreter;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Presentation.Graphics
{
    /// <summary>Local rendering controls and isolated, scope-owned material instances.</summary>
    internal sealed class GraphicsService : IDisposable
    {
        private readonly PresentationResources resources;
        private readonly EntityService entities;
        private readonly Dictionary<(Renderer, int), MaterialBinding> materials = new Dictionary<(Renderer, int), MaterialBinding>();
        private readonly GraphicsGeometry geometry;
        private readonly GraphicsVolumes volumes;
        private QualitySnapshot quality;
        private readonly Dictionary<int, QualitySnapshot> qualityProfiles = new Dictionary<int, QualitySnapshot>();
        private EnvironmentSnapshot environment;
        private Script Script => resources.Script;
        internal GraphicsService(PresentationResources resources, EntityService entities) { this.resources = resources; this.entities = entities; geometry = new GraphicsGeometry(resources, entities); volumes = new GraphicsVolumes(resources); }

        internal void Register()
        {
            var graphics = resources.Module("Graphics");
            geometry.Register(graphics); volumes.Register(graphics); resources.Textures.Register(graphics);
            Bind(graphics, "getDevice", 0, 0, a =>
            {
                var table = new Table(Script);
                table.Set("name", DynValue.NewString(SystemInfo.graphicsDeviceName));
                table.Set("api", DynValue.NewString(SystemInfo.graphicsDeviceType.ToString()));
                table.Set("memoryMB", DynValue.NewNumber(SystemInfo.graphicsMemorySize));
                table.Set("maxTextureSize", DynValue.NewNumber(SystemInfo.maxTextureSize));
                table.Set("supportsCompute", DynValue.NewBoolean(SystemInfo.supportsComputeShaders));
                table.Set("headless", DynValue.NewBoolean(SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null));
                var pipeline = GraphicsSettings.currentRenderPipeline;
                table.Set("pipeline", DynValue.NewString(pipeline == null ? "BuiltIn" : pipeline.GetType().Name));
                return DynValue.NewTable(table);
            });
            Bind(graphics, "getQualityLevels", 0, 0, a =>
            {
                var table = new Table(Script); var names = QualitySettings.names;
                for (var i = 0; i < names.Length; i++) table.Set(i + 1, DynValue.NewString(names[i]));
                return DynValue.NewTable(table);
            });
            Bind(graphics, "getQuality", 0, 0, a => new QualitySnapshot().ToLua(Script));
            Bind(graphics, "setQuality", 1, 1, a => SetQuality(Table(a[0])));
            Bind(graphics, "getEnvironment", 0, 0, a => new EnvironmentSnapshot().ToLua(resources));
            Bind(graphics, "setEnvironment", 1, 1, a => SetEnvironment(Table(a[0])));
            Bind(graphics, "bindMaterial", 2, 4, a => BindMaterial(entities.Resolve(a[0]), String(a[1]), a.Count > 2 && !a[2].IsNil() ? Int(a[2], 0, 63) : 0, resources.Scope(a, 3)));
            Bind(graphics, "getRenderer", 1, 2, a => RendererHandle(entities.Resolve(a[0]), a.Count == 2 ? Int(a[1], 1, 256) - 1 : 0));
            Bind(graphics, "getRendererCount", 1, 1, a => DynValue.NewNumber(entities.Resolve(a[0]).Object.GetComponentsInChildren<Renderer>(true).Length));
            Bind(graphics, "getLight", 1, 2, a => LightHandle(entities.Resolve(a[0]), a.Count == 2 ? Int(a[1], 1, 256) - 1 : 0));
            Bind(graphics, "particles", 1, 2, a => Particles(entities.Resolve(a[0]), a.Count == 2 ? Int(a[1], 1, 256) - 1 : 0));
        }

        private DynValue SetQuality(Table options)
        {
            Keys(options, "level", "vSync", "antiAliasing", "lodBias", "shadowDistance", "textureMipmapLimit", "anisotropicFiltering", "shadows");
            var level = options.Get("level").IsNil() ? (int?)null : Int(options.Get("level"), 1, QualitySettings.names.Length) - 1;
            var vsync = options.Get("vSync").IsNil() ? (int?)null : Int(options.Get("vSync"), 0, 4);
            var aa = options.Get("antiAliasing").IsNil() ? (int?)null : Int(options.Get("antiAliasing"), 0, 8);
            if (aa.HasValue && aa != 0 && aa != 2 && aa != 4 && aa != 8) throw new ScriptRuntimeException("Anti-aliasing must be 0, 2, 4 or 8.");
            var lod = options.Get("lodBias").IsNil() ? (float?)null : Range(options.Get("lodBias"), 0.01f, 10);
            var distance = options.Get("shadowDistance").IsNil() ? (float?)null : Range(options.Get("shadowDistance"), 0, 100000);
            var mip = options.Get("textureMipmapLimit").IsNil() ? (int?)null : Int(options.Get("textureMipmapLimit"), 0, 8);
            var anisotropic = options.Get("anisotropicFiltering").IsNil() ? (AnisotropicFiltering?)null : EnumValue<AnisotropicFiltering>(options.Get("anisotropicFiltering"));
            var shadows = options.Get("shadows").IsNil() ? (ShadowQuality?)null : EnumValue<ShadowQuality>(options.Get("shadows"));
            quality ??= new QualitySnapshot();
            if (level.HasValue && QualitySettings.GetQualityLevel() != level.Value) QualitySettings.SetQualityLevel(level.Value, true);
            var activeLevel = QualitySettings.GetQualityLevel();
            if (!qualityProfiles.ContainsKey(activeLevel)) qualityProfiles.Add(activeLevel, new QualitySnapshot());
            if (vsync.HasValue) QualitySettings.vSyncCount = vsync.Value;
            if (aa.HasValue) QualitySettings.antiAliasing = aa.Value;
            if (lod.HasValue) QualitySettings.lodBias = lod.Value;
            if (distance.HasValue) QualitySettings.shadowDistance = distance.Value;
            if (mip.HasValue) QualitySettings.globalTextureMipmapLimit = mip.Value;
            if (anisotropic.HasValue) QualitySettings.anisotropicFiltering = anisotropic.Value;
            if (shadows.HasValue) QualitySettings.shadows = shadows.Value;
            return new QualitySnapshot().ToLua(Script);
        }

        private DynValue SetEnvironment(Table options)
        {
            Keys(options, "fog", "fogColor", "fogMode", "fogDensity", "fogStart", "fogEnd", "ambientColor", "ambientIntensity", "reflectionIntensity");
            var next = new EnvironmentSnapshot();
            next.Fog = OptionalBool(options, "fog", next.Fog);
            if (!options.Get("fogColor").IsNil()) next.FogColor = ParseColor(options.Get("fogColor"));
            if (!options.Get("fogMode").IsNil()) next.FogMode = EnumValue<FogMode>(options.Get("fogMode"));
            next.Density = Optional(options, "fogDensity", next.Density, 0, 1);
            next.Start = Optional(options, "fogStart", next.Start, 0, 100000);
            next.End = Optional(options, "fogEnd", next.End, 0, 100000);
            if (next.Start > next.End) throw new ScriptRuntimeException("Fog start exceeds end.");
            if (!options.Get("ambientColor").IsNil()) next.Ambient = ParseColor(options.Get("ambientColor"));
            next.Intensity = Optional(options, "ambientIntensity", next.Intensity, 0, 8);
            next.Reflection = Optional(options, "reflectionIntensity", next.Reflection, 0, 1);
            if (environment == null || environment.Scene != next.Scene) environment = new EnvironmentSnapshot();
            next.Restore(); return next.ToLua(resources);
        }
        private static T EnumValue<T>(DynValue value) where T : struct, Enum
        {
            if (!Enum.TryParse<T>(String(value), true, out var result) || !Enum.IsDefined(typeof(T), result)) throw new ScriptRuntimeException("Invalid rendering option.");
            return result;
        }

        private DynValue BindMaterial(EntityRecord entity, string address, int slot, ResourceScope owner)
        {
            NetworkAuthority.RequireLocalHierarchy(entity.Object);
            var renderer = entity.Object.GetComponent<Renderer>() ?? throw new ScriptRuntimeException("Entity root has no Renderer.");
            if (slot >= renderer.sharedMaterials.Length || materials.ContainsKey((renderer, slot))) throw new ScriptRuntimeException("Invalid or already bound renderer slot.");
            return resources.Load(owner, "graphics-material", new[] { (address, "material") }, (scope, loaded) =>
            {
                if (!entity.Alive || renderer == null || materials.Count >= 128 || materials.ContainsKey((renderer, slot))) throw new InvalidOperationException("Renderer unavailable or already bound.");
                NetworkAuthority.RequireLocalHierarchy(entity.Object);
                var source = loaded[0] as Material ?? throw new InvalidOperationException("Missing Material asset.");
                var slots = renderer.sharedMaterials;
                if (slot >= slots.Length) throw new InvalidOperationException("Renderer slot changed.");
                var original = slots[slot]; var clone = new Material(source) { hideFlags = HideFlags.DontSave };
                scope.Track(new Cleanup(() => Destroy(clone)));
                var binding = new MaterialBinding(this, entity, renderer, slot, original, clone, scope);
                scope.Track(binding);
                slots[slot] = clone; renderer.sharedMaterials = slots;
                materials.Add((renderer, slot), binding);
                binding.EntityRegistration = entity.Scope.TrackDependency(new Cleanup(scope.Dispose));
                return binding.Handle;
            });
        }
        /// <summary>Uses the same slot registry as Lua material bindings, retaining a private clone and asset lease.</summary>
        internal bool SetBehaviorMaterial(EntityRecord entity, Renderer renderer, int slot, AssetLease lease)
        {
            if (!entity.Alive || renderer == null || slot < 0 || slot >= renderer.sharedMaterials.Length) return false;
            NetworkAuthority.RequireLocalHierarchy(entity.Object);
            materials.TryGetValue((renderer, slot), out var previous);
            if (previous != null && !previous.BehaviorOwned || previous == null && materials.Count >= 128) return false;
            var lifetime = entity.Scope.CreateChild("behavior-material");
            try
            {
                var slots = renderer.sharedMaterials;
                var original = previous != null && previous.Alive ? previous.Original : slots[slot];
                var clone = new Material((Material)lease.Value) { hideFlags = HideFlags.DontSave };
                lifetime.Track(new Cleanup(() => Destroy(clone)));
                lease.TransferTo(lifetime);
                var binding = new MaterialBinding(this, entity, renderer, slot, original, clone, lifetime) { BehaviorOwned = true };
                lifetime.Track(binding);
                slots[slot] = clone;
                renderer.sharedMaterials = slots;
                // The previous binding no longer owns the slot. Its cleanup does not restore the original material.
                materials[(renderer, slot)] = binding;
                if (previous != null) previous.Scope.Dispose();
                return true;
            }
            catch { lifetime.Dispose(); throw; }
        }

        private DynValue RendererHandle(EntityRecord entity, int index)
        {
            var renderers = entity.Object.GetComponentsInChildren<Renderer>(true);
            if (index >= renderers.Length) return DynValue.Nil;
            var native = renderers[index]; var table = new Table(Script);
            void Method(string name, int min, int max, Func<CallbackArguments, DynValue> callback) => Bind(table, name, min + 1, max + 1, a =>
            {
                if (a[0].Type != DataType.Table || a[0].Table != table || !entity.Alive || native == null || (native.transform != entity.Object.transform && !native.transform.IsChildOf(entity.Object.transform))) throw new ScriptRuntimeException("Invalid renderer handle.");
                return callback(a);
            });
            Method("isVisible", 0, 0, a => DynValue.NewBoolean(native.isVisible));
            Method("isEnabled", 0, 0, a => DynValue.NewBoolean(native.enabled));
            Method("setEnabled", 1, 1, a => { NetworkAuthority.RequireScriptMutation(entity); native.enabled = Boolean(a[1]); return DynValue.Nil; });
            Method("setSorting", 2, 2, a =>
            {
                NetworkAuthority.RequireScriptMutation(entity);
                var layer = String(a[1]); var order = Int(a[2], -32768, 32767);
                if (!SortingLayer.layers.Any(value => value.name == layer)) throw new ScriptRuntimeException("Unknown sorting layer.");
                native.sortingLayerName = layer; native.sortingOrder = order; return DynValue.Nil;
            });
            Method("getMaterialCount", 0, 0, a => DynValue.NewNumber(native.sharedMaterials.Length));
            Method("setShadows", 2, 2, a =>
            {
                NetworkAuthority.RequireScriptMutation(entity);
                var cast = EnumValue<ShadowCastingMode>(a[1]); var receive = Boolean(a[2]);
                native.shadowCastingMode = cast; native.receiveShadows = receive; return DynValue.Nil;
            });
            Method("getBounds", 0, 0, a =>
            {
                var bounds = native.bounds; var value = new Table(Script);
                value.Set("center", Vector(Script, bounds.center)); value.Set("size", Vector(Script, bounds.size)); return DynValue.NewTable(value);
            });
            return DynValue.NewTable(table);
        }
        /// <summary>Accesses an existing local light without exposing native components or arbitrary shader state.</summary>
        private DynValue LightHandle(EntityRecord entity, int index)
        {
            var lights = entity.Object.GetComponentsInChildren<Light>(true);
            if (index >= lights.Length) return DynValue.Nil;
            var light = lights[index]; var table = new Table(Script);
            bool Alive() => entity.Alive && light != null && (light.transform == entity.Object.transform || light.transform.IsChildOf(entity.Object.transform));
            Bind(table, "isAlive", 1, 1, a => DynValue.NewBoolean(a[0].Type == DataType.Table && a[0].Table == table && Alive()));
            void Method(string name, int min, int max, Func<CallbackArguments, DynValue> callback) => Bind(table, name, min + 1, max + 1, a =>
            {
                if (a[0].Type != DataType.Table || a[0].Table != table || !Alive()) throw new ScriptRuntimeException("Expected this live light.");
                return callback(a);
            });
            Method("get", 0, 0, a =>
            {
                var row = new Table(Script);
                row.Set("type", DynValue.NewString(light.type.ToString()));
                row.Set("enabled", DynValue.NewBoolean(light.enabled));
                row.Set("color", resources.ColorValue(light.color));
                row.Set("intensity", DynValue.NewNumber(light.intensity));
                row.Set("range", DynValue.NewNumber(light.range));
                row.Set("spotAngle", DynValue.NewNumber(light.spotAngle));
                row.Set("shadows", DynValue.NewString(light.shadows.ToString()));
                return DynValue.NewTable(row);
            });
            Method("configure", 1, 1, a =>
            {
                NetworkAuthority.RequireScriptMutation(entity);
                var row = Table(a[1]); Keys(row, "enabled", "color", "intensity", "range", "spotAngle", "shadows");
                var enabled = OptionalBool(row, "enabled", light.enabled);
                var color = row.Get("color").IsNil() ? light.color : ParseColor(row.Get("color"));
                var intensity = Optional(row, "intensity", light.intensity, 0, 100000);
                var range = Optional(row, "range", light.range, 0.01f, 100000);
                var angle = Optional(row, "spotAngle", light.spotAngle, 1, 179);
                var shadows = row.Get("shadows").IsNil() ? light.shadows : EnumValue<LightShadows>(row.Get("shadows"));
                if (!row.Get("spotAngle").IsNil() && light.type != LightType.Spot) throw new ScriptRuntimeException("Spot angle requires a spot light.");
                light.enabled = enabled; light.color = color; light.intensity = intensity; light.range = range;
                if (light.type == LightType.Spot) light.spotAngle = angle;
                light.shadows = shadows;
                return DynValue.Nil;
            });
            return DynValue.NewTable(table);
        }

        private DynValue Particles(EntityRecord entity, int index)
        {
            var all = entity.Object.GetComponentsInChildren<ParticleSystem>(true);
            if (index >= all.Length) return DynValue.Nil;
            var native = all[index]; var table = new Table(Script);
            void Method(string name, int min, int max, bool mutate, Func<CallbackArguments, DynValue> callback) => Bind(table, name, min + 1, max + 1, a =>
            {
                if (a[0].Type != DataType.Table || a[0].Table != table || !entity.Alive || native == null || (native.transform != entity.Object.transform && !native.transform.IsChildOf(entity.Object.transform))) throw new ScriptRuntimeException("Invalid particle system handle.");
                if (mutate) { NetworkAuthority.RequireScriptMutation(entity); }
                return callback(a);
            });
            Method("configure", 1, 1, true, a => { ParticleConfiguration.Configure(native, Table(a[1])); return DynValue.Nil; });
            Method("configureAdvanced", 1, 1, true, a => { ParticleAdvanced.Configure(native, Table(a[1])); return DynValue.Nil; });
            Method("play", 0, 0, true, a => { native.Play(false); return DynValue.Nil; });
            Method("pause", 0, 0, true, a => { native.Pause(false); return DynValue.Nil; });
            Method("stop", 0, 1, true, a => { native.Stop(false, a.Count == 2 && Boolean(a[1]) ? ParticleSystemStopBehavior.StopEmittingAndClear : ParticleSystemStopBehavior.StopEmitting); return DynValue.Nil; });
            Method("emit", 1, 1, true, a => { native.Emit(Int(a[1], 0, 10000)); return DynValue.Nil; });
            Method("getCount", 0, 0, false, a => DynValue.NewNumber(native.particleCount));
            Method("isPlaying", 0, 0, false, a => DynValue.NewBoolean(native.isPlaying));
            Method("setSpeed", 1, 1, true, a => { var main = native.main; main.simulationSpeed = Range(a[1], 0, 10); return DynValue.Nil; });
            Method("setStartColor", 1, 1, true, a => { var main = native.main; main.startColor = ParseColor(a[1]); return DynValue.Nil; });
            return DynValue.NewTable(table);
        }
        internal void Poll()
        {
            geometry.Poll();
            foreach (var material in materials.Values.ToArray()) if (!material.Alive) material.Scope.Dispose();
        }
        public void Dispose()
        {
            try { try { geometry.Dispose(); } finally { volumes.Dispose(); } }
            finally { DisposeMaterialsAndSettings(); }
        }
        private void DisposeMaterialsAndSettings()
        {
            try { foreach (var material in materials.Values.ToArray()) material.Scope.Dispose(); }
            finally
            {
                try
                {
                    foreach (var profile in qualityProfiles.Values) profile.Restore();
                    quality?.Restore();
                }
                finally { if (environment != null && environment.Scene == SceneManager.GetActiveScene().handle) environment.Restore(); }
            }
        }

        private sealed class MaterialBinding : IDisposable
        {
            private readonly GraphicsService service;
            private readonly EntityRecord entity;
            private readonly Renderer renderer;
            private readonly Material original, material;
            private readonly int slot;
            private readonly Dictionary<string, ResourceScope> textures = new Dictionary<string, ResourceScope>(StringComparer.Ordinal);
            private readonly Dictionary<string, int> revisions = new Dictionary<string, int>(StringComparer.Ordinal);
            private bool disposed;
            internal bool BehaviorOwned;
            internal Material Original => original;
            internal ResourceScope.Registration EntityRegistration;
            internal readonly ResourceScope Scope;
            internal readonly DynValue Handle;
            internal bool Alive => !disposed && !Scope.IsDisposed && entity.Alive && renderer != null && material != null && !NetworkAuthority.IsNetworked(entity.Object) && slot < renderer.sharedMaterials.Length && renderer.sharedMaterials[slot] == material;
            internal MaterialBinding(GraphicsService service, EntityRecord entity, Renderer renderer, int slot, Material original, Material material, ResourceScope scope)
            {
                this.service = service; this.entity = entity; this.renderer = renderer; this.slot = slot; this.original = original; this.material = material; Scope = scope;
                var table = new Table(service.Script); Handle = DynValue.NewTable(table);
                Bind(table, "isAlive", 1, 1, a => DynValue.NewBoolean(a[0].Type == DataType.Table && a[0].Table == table && Alive));
                void Method(string name, int min, int max, Func<CallbackArguments, DynValue> callback) => Bind(table, name, min + 1, max + 1, a =>
                {
                    if (a[0].Type != DataType.Table || a[0].Table != table || !Alive) throw new ScriptRuntimeException("Expected this live material binding.");
                    NetworkAuthority.RequireLocalHierarchy(entity.Object);
                    if (!name.StartsWith("get", StringComparison.Ordinal) && name != "hasProperty") { NetworkAuthority.RequireScriptMutation(entity); ExecutionPolicy.RequireMutation(Scope); }
                    return callback(a);
                });
                string Property(DynValue value, Func<string, bool> accepts)
                {
                    var name = String(value); if (!accepts(name)) throw new ScriptRuntimeException("Unknown or incompatible shader property: " + name); return name;
                }
                Method("hasProperty", 1, 1, a => DynValue.NewBoolean(material.HasProperty(String(a[1]))));
                Method("getFloat", 1, 1, a => DynValue.NewNumber(material.GetFloat(Property(a[1], material.HasFloat))));
                Method("setFloat", 2, 2, a => { material.SetFloat(Property(a[1], material.HasFloat), Number(a[2])); return DynValue.Nil; });
                Method("getColor", 1, 1, a => service.resources.ColorValue(material.GetColor(Property(a[1], material.HasColor))));
                Method("setColor", 2, 2, a => { material.SetColor(Property(a[1], material.HasColor), ParseColor(a[2])); return DynValue.Nil; });
                Method("setVector", 2, 2, a =>
                {
                    var v = Table(a[2]); Keys(v, "x", "y", "z", "w");
                    material.SetVector(Property(a[1], material.HasVector), new Vector4(Number(v.Get("x")), Number(v.Get("y")), Number(v.Get("z")), Number(v.Get("w")))); return DynValue.Nil;
                });
                Method("setTextureTransform", 3, 3, a =>
                {
                    var property = Property(a[1], material.HasTexture);
                    var scale = Table(a[2]); var offset = Table(a[3]); Keys(scale, "x", "y"); Keys(offset, "x", "y");
                    var nextScale = new Vector2(Range(scale.Get("x"), -1000, 1000), Range(scale.Get("y"), -1000, 1000));
                    var nextOffset = new Vector2(Range(offset.Get("x"), -1000, 1000), Range(offset.Get("y"), -1000, 1000));
                    material.SetTextureScale(property, nextScale); material.SetTextureOffset(property, nextOffset); return DynValue.Nil;
                });
                Method("setTexture", 2, 2, a => SetTexture(Property(a[1], material.HasTexture), String(a[2])));
                Method("setRuntimeTexture", 2, 2, a => SetRuntimeTexture(Property(a[1], material.HasTexture), a[2]));
                Method("setRenderQueue", 1, 1, a => { material.renderQueue = Int(a[1], -1, 5000); return DynValue.Nil; });
                Method("setKeyword", 2, 2, a => { var keyword = String(a[1]); if (Boolean(a[2])) material.EnableKeyword(keyword); else material.DisableKeyword(keyword); return DynValue.Nil; });
                Method("dispose", 0, 0, a => { Scope.CloseFromScript(); return DynValue.Nil; });
            }
            private DynValue SetRuntimeTexture(string property, DynValue handle)
            {
                if (!revisions.ContainsKey(property) && revisions.Count >= 32) throw new ScriptRuntimeException("Texture property capacity exceeded.");
                var scope = Scope.CreateChild("runtime-material-texture");
                try
                {
                    var texture = service.resources.Textures.Attach(handle, scope);
                    revisions.TryGetValue(property, out var revision);
                    revisions[property] = checked(revision + 1);
                    material.SetTexture(property, texture);
                    textures.TryGetValue(property, out var old);
                    textures[property] = scope;
                    scope.Track(new Cleanup(() =>
                    {
                        if (textures.TryGetValue(property, out var current) && current == scope)
                        {
                            if (material != null && material.GetTexture(property) == texture) material.SetTexture(property, null);
                            textures.Remove(property);
                        }
                    }));
                    old?.Dispose();
                    return Handle;
                }
                catch { scope.Dispose(); throw; }
            }

            private DynValue SetTexture(string property, string address)
            {
                if (!revisions.ContainsKey(property) && revisions.Count >= 32) throw new ScriptRuntimeException("Texture property capacity exceeded.");
                revisions.TryGetValue(property, out var previous); var revision = checked(previous + 1); revisions[property] = revision;
                return service.resources.Load(Scope, "material-texture", new[] { (address, "texture") }, (scope, loaded) =>
                {
                    if (!Alive || revisions[property] != revision || !(loaded[0] is Texture texture)) throw new InvalidOperationException("Texture request superseded or unavailable.");
                    material.SetTexture(property, texture);
                    textures.TryGetValue(property, out var old);
                    textures[property] = scope;
                    old?.Dispose();
                    scope.Track(new Cleanup(() => { if (textures.TryGetValue(property, out var current) && current == scope) { if (material != null) material.SetTexture(property, null); textures.Remove(property); } }));
                    return Handle;
                });
            }
            public void Dispose()
            {
                if (disposed) return; disposed = true; EntityRegistration?.Dispose();
                if (renderer != null)
                {
                    var slots = renderer.sharedMaterials;
                    if (slot < slots.Length && slots[slot] == material) { slots[slot] = original; renderer.sharedMaterials = slots; }
                }
                if (service.materials.TryGetValue((renderer, slot), out var current) && current == this) service.materials.Remove((renderer, slot));
            }
        }

        private sealed class QualitySnapshot
        {
            private readonly int level = QualitySettings.GetQualityLevel(), vsync = QualitySettings.vSyncCount, aa = QualitySettings.antiAliasing, mip = QualitySettings.globalTextureMipmapLimit;
            private readonly float lod = QualitySettings.lodBias, distance = QualitySettings.shadowDistance;
            private readonly ShadowQuality shadows = QualitySettings.shadows;
            private readonly AnisotropicFiltering anisotropic = QualitySettings.anisotropicFiltering;
            internal DynValue ToLua(Script script)
            {
                var table = new Table(script);
                table.Set("level", DynValue.NewNumber(level + 1)); table.Set("vSync", DynValue.NewNumber(vsync)); table.Set("antiAliasing", DynValue.NewNumber(aa)); table.Set("textureMipmapLimit", DynValue.NewNumber(mip)); table.Set("lodBias", DynValue.NewNumber(lod)); table.Set("shadowDistance", DynValue.NewNumber(distance)); table.Set("shadows", DynValue.NewString(shadows.ToString())); table.Set("anisotropicFiltering", DynValue.NewString(anisotropic.ToString())); return DynValue.NewTable(table);
            }
            internal void Restore()
            {
                if (QualitySettings.GetQualityLevel() != level) QualitySettings.SetQualityLevel(level, true);
                QualitySettings.vSyncCount = vsync; QualitySettings.antiAliasing = aa; QualitySettings.globalTextureMipmapLimit = mip;
                QualitySettings.lodBias = lod; QualitySettings.shadowDistance = distance; QualitySettings.shadows = shadows; QualitySettings.anisotropicFiltering = anisotropic;
            }
        }
        private sealed class EnvironmentSnapshot
        {
            internal readonly SceneHandle Scene = SceneManager.GetActiveScene().handle;
            internal bool Fog = RenderSettings.fog;
            internal Color FogColor = RenderSettings.fogColor, Ambient = RenderSettings.ambientLight;
            internal FogMode FogMode = RenderSettings.fogMode;
            internal float Density = RenderSettings.fogDensity, Start = RenderSettings.fogStartDistance, End = RenderSettings.fogEndDistance, Intensity = RenderSettings.ambientIntensity, Reflection = RenderSettings.reflectionIntensity;
            internal void Restore()
            {
                RenderSettings.fog = Fog; RenderSettings.fogColor = FogColor; RenderSettings.fogMode = FogMode; RenderSettings.fogDensity = Density;
                RenderSettings.fogStartDistance = Start; RenderSettings.fogEndDistance = End; RenderSettings.ambientLight = Ambient; RenderSettings.ambientIntensity = Intensity; RenderSettings.reflectionIntensity = Reflection;
            }
            internal DynValue ToLua(PresentationResources resources)
            {
                var table = new Table(resources.Script); table.Set("fog", DynValue.NewBoolean(Fog)); table.Set("fogColor", resources.ColorValue(FogColor)); table.Set("fogMode", DynValue.NewString(FogMode.ToString())); table.Set("fogDensity", DynValue.NewNumber(Density)); table.Set("fogStart", DynValue.NewNumber(Start)); table.Set("fogEnd", DynValue.NewNumber(End)); table.Set("ambientColor", resources.ColorValue(Ambient)); table.Set("ambientIntensity", DynValue.NewNumber(Intensity)); table.Set("reflectionIntensity", DynValue.NewNumber(Reflection)); return DynValue.NewTable(table);
            }
        }
    }
}
