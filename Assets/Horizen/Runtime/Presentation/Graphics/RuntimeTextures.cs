using System;
using System.Collections.Generic;
using Horizen.Lifetimes;
using MoonSharp.Interpreter;
using UnityEngine;
using UnityEngine.Rendering;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Presentation.Graphics
{
    /// <summary>Owns bounded writable textures and exposes borrowed render targets through authenticated handle identities.</summary>
    internal sealed class RuntimeTextures
    {
        private readonly PresentationResources resources;
        private readonly Dictionary<Table, Entry> entries = new Dictionary<Table, Entry>();
        private int pixels;
        internal RuntimeTextures(PresentationResources resources) => this.resources = resources;

        internal void Register(Table graphics)
        {
            Bind(graphics, "createTexture", 1, 2, a => Create(Table(a[0]), resources.Scope(a, 1)));
        }

        private DynValue Create(Table options, ResourceScope owner)
        {
            Keys(options, "width", "height", "color", "linear", "filter", "wrap");
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) throw new ScriptRuntimeException("Textures require a graphics device.");
            var width = Int(options.Get("width"), 1, Math.Min(1024, SystemInfo.maxTextureSize));
            var height = Int(options.Get("height"), 1, Math.Min(1024, SystemInfo.maxTextureSize));
            var count = width * height;
            if (entries.Count >= 64 || pixels + count > 4194304) throw new ScriptRuntimeException("Runtime texture budget exceeded.");
            var color = options.Get("color").IsNil() ? Color.clear : ParseColor(options.Get("color"));
            var linear = OptionalBool(options, "linear", false);
            var filter = options.Get("filter").IsNil() ? "Bilinear" : String(options.Get("filter"));
            var wrap = options.Get("wrap").IsNil() ? "Clamp" : String(options.Get("wrap"));
            if (filter != "Point" && filter != "Bilinear" || wrap != "Clamp" && wrap != "Repeat") throw new ScriptRuntimeException("Unsupported filter or wrap mode.");
            var scope = owner.CreateChild("runtime-texture");
            try
            {
                var native = new Texture2D(width, height, TextureFormat.RGBA32, false, linear)
                {
                    name = "Horizen Runtime Texture", hideFlags = HideFlags.DontSave,
                    filterMode = (FilterMode)Enum.Parse(typeof(FilterMode), filter), wrapMode = (TextureWrapMode)Enum.Parse(typeof(TextureWrapMode), wrap)
                };
                pixels += count;
                scope.Track(new Cleanup(() => { pixels -= count; Destroy(native); }));
                var data = new Color[count];
                Array.Fill(data, color);
                native.SetPixels(data); native.Apply(false, false);
                var table = new Table(resources.Script);
                var handle = DynValue.NewTable(table);
                Add(handle, native, scope);
                bool Alive() => !scope.IsDisposed && native != null;
                bool Matches(CallbackArguments a) => a[0].Type == DataType.Table && a[0].Table == table;
                Bind(table, "isAlive", 1, 1, a => DynValue.NewBoolean(Matches(a) && Alive()));
                void Method(string name, int min, int max, Func<CallbackArguments, DynValue> call) => Bind(table, name, min + 1, max + 1, a =>
                {
                    if (!Matches(a) || !Alive()) throw new ScriptRuntimeException("Expected this live texture.");
                    if (!name.StartsWith("get", StringComparison.Ordinal)) ExecutionPolicy.RequireMutation(scope);
                    return call(a);
                });
                Method("getWidth", 0, 0, a => DynValue.NewNumber(width));
                Method("getHeight", 0, 0, a => DynValue.NewNumber(height));
                Method("getPixel", 2, 2, a => resources.ColorValue(native.GetPixel(Int(a[1], 0, width - 1), Int(a[2], 0, height - 1))));
                Method("fill", 1, 1, a =>
                {
                    var next = ParseColor(a[1]);
                    Array.Fill(data, next);
                    native.SetPixels(data); native.Apply(false, false);
                    return DynValue.Nil;
                });
                Method("setPixels", 5, 5, a =>
                {
                    var x = Int(a[1], 0, width - 1); var y = Int(a[2], 0, height - 1);
                    var w = Int(a[3], 1, width - x); var h = Int(a[4], 1, height - y);
                    if (w * h > 16384) throw new ScriptRuntimeException("At most 16384 pixels per update.");
                    var values = Table(a[5]);
                    if (values.MetaTable != null || values.Length != w * h || System.Linq.Enumerable.Count(values.Pairs) != values.Length) throw new ScriptRuntimeException("Expected one color per pixel.");
                    var patch = new Color[w * h];
                    for (var i = 0; i < patch.Length; i++) patch[i] = ParseColor(values.Get(i + 1));
                    native.SetPixels(x, y, w, h, patch); native.Apply(false, false);
                    return DynValue.Nil;
                });
                Method("close", 0, 0, a => { scope.CloseFromScript(); return DynValue.Nil; });
                return handle;
            }
            catch { scope.Dispose(); throw; }
        }

        internal void Add(DynValue handle, Texture texture, ResourceScope owner)
        {
            if (entries.Count >= 64) throw new ScriptRuntimeException("Texture handle budget exceeded.");
            var table = Table(handle);
            entries.Add(table, new Entry(texture, owner));
            owner.Track(new Cleanup(() => entries.Remove(table)));
        }

        /// <summary>Links a consumer lifetime to the source; clears references before the native texture is destroyed.</summary>
        internal Texture Attach(DynValue handle, ResourceScope consumer)
        {
            if (handle.Type != DataType.Table || !entries.TryGetValue(handle.Table, out var entry) || entry.Owner.IsDisposed || entry.Texture == null)
                throw new ScriptRuntimeException("Expected a live runtime texture or render target.");
            ExecutionPolicy.RequireAllocation(entry.Owner);
            var registration = entry.Owner.TrackDependency(new Cleanup(consumer.Dispose));
            consumer.Track(registration);
            return entry.Texture;
        }

        private sealed class Entry
        {
            internal readonly Texture Texture;
            internal readonly ResourceScope Owner;
            internal Entry(Texture texture, ResourceScope owner) { Texture = texture; Owner = owner; }
        }
    }
}
