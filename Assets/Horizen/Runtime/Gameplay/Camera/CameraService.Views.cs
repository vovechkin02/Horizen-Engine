using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Horizen.Networking;
using Horizen.Presentation;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay.Cameras
{
    internal sealed partial class CameraService
    {
        private Record stackBase;
        private IList nativeStack;
        private readonly List<OverlayState> stackOverlays = new List<OverlayState>();
        private sealed class OverlayState
        {
            internal Record Record;
            internal Component Data;
            internal object RenderType;
            internal bool Render;
            internal bool Listener;
        }

        /// <summary>Optional URP adapter using only the known public UniversalAdditionalCameraData API.</summary>
        private static Type UrpType() => Type.GetType("UnityEngine.Rendering.Universal.UniversalAdditionalCameraData, Unity.RenderPipelines.Universal.Runtime")
            ?? throw new NotSupportedException("URP camera stacking requires the Universal Render Pipeline package.");

        private void ConfigureView(Record record, Table options)
        {
            NetworkAuthority.RequireLocalHierarchy(record.Entity.Object);
            PresentationResources.Keys(options, "viewport", "clearFlags", "background", "depth", "targetDisplay", "allowHDR", "allowMSAA", "fovDamping");
            if (layout.Any(entry => entry.Camera == record) && (!options.Get("viewport").IsNil() || !options.Get("targetDisplay").IsNil()))
                throw new InvalidOperationException("Clear the layout before changing its viewport or display.");
            var cam = record.Camera;
            var viewport = cam.rect;
            if (!options.Get("viewport").IsNil())
            {
                var t = Table(options.Get("viewport"));
                PresentationResources.Keys(t, "x", "y", "width", "height");
                viewport = new Rect(Range(t.Get("x"), 0, 1), Range(t.Get("y"), 0, 1), Range(t.Get("width"), 0.001f, 1), Range(t.Get("height"), 0.001f, 1));
                if (viewport.xMax > 1.00001f || viewport.yMax > 1.00001f) throw new ArgumentException("Viewport must remain inside the display.");
            }
            var flags = cam.clearFlags;
            if (!options.Get("clearFlags").IsNil() && (!Enum.TryParse<CameraClearFlags>(String(options.Get("clearFlags")), true, out flags) || !Enum.IsDefined(typeof(CameraClearFlags), flags))) throw new ArgumentException("Invalid camera clear flags.");
            var color = options.Get("background").IsNil() ? cam.backgroundColor : PresentationResources.ParseColor(options.Get("background"));
            var depth = PresentationResources.Optional(options, "depth", cam.depth, -100, 100);
            var display = options.Get("targetDisplay").IsNil() ? cam.targetDisplay : StageNineValues.Integer(options.Get("targetDisplay"), 0, 7);
            var hdr = PresentationResources.OptionalBool(options, "allowHDR", cam.allowHDR);
            var msaa = PresentationResources.OptionalBool(options, "allowMSAA", cam.allowMSAA);
            float? damping = null;
            if (!options.Get("fovDamping").IsNil()) { CheckNative(record); damping = Range(options.Get("fovDamping"), 0, 100); }
            cam.rect = viewport; cam.clearFlags = flags; cam.backgroundColor = color; cam.depth = depth; cam.targetDisplay = display; cam.allowHDR = hdr; cam.allowMSAA = msaa;
            if (damping.HasValue) record.Controller.ActiveViewType.FieldOfViewDamping = damping.Value;
        }

        private void SetStack(Record record, Table list)
        {
            if (layout.Count != 0) throw new InvalidOperationException("Clear the camera layout before configuring a URP stack.");
            if (!Application.isPlaying || active != record || !record.Entity.Owned || !record.Alive) throw new InvalidOperationException("Stacking requires an active engine-owned base camera in Play Mode.");
            NetworkAuthority.RequireLocalHierarchy(record.Entity.Object);
            if (list.MetaTable != null || list.Length > 8 || list.Pairs.Count() != list.Length) throw new ArgumentException("Expected a dense list of up to eight overlays.");
            var type = UrpType();
            var renderProperty = type.GetProperty("renderType") ?? throw new NotSupportedException("URP renderType API unavailable.");
            var stackProperty = type.GetProperty("cameraStack") ?? throw new NotSupportedException("URP cameraStack API unavailable.");
            var baseData = record.Camera.GetComponent(type) ?? throw new InvalidOperationException("Base camera requires authored URP additional camera data.");
            if (renderProperty.GetValue(baseData).ToString() != "Base") throw new InvalidOperationException("Expected a URP Base camera.");
            var stack = stackProperty.GetValue(baseData) as IList ?? throw new NotSupportedException("This renderer does not support camera stacking.");
            if (stackBase != record && stack.Count != 0) throw new InvalidOperationException("An authored camera stack is already present.");
            var overlays = new List<OverlayState>();
            for (var i = 1; i <= list.Length; i++)
            {
                var overlay = Resolve(list.Get(i));
                if (overlay == record || !overlay.Entity.Owned || overlay.Controller != null || !overlay.Entity.Object.activeInHierarchy || overlays.Any(x => x.Record == overlay)) throw new ArgumentException("Expected distinct active owned generic overlay cameras.");
                NetworkAuthority.RequireLocalHierarchy(overlay.Entity.Object);
                var data = overlay.Camera.GetComponent(type) ?? throw new InvalidOperationException("Overlay requires authored URP additional camera data.");
                overlays.Add(new OverlayState { Record = overlay, Data = data });
            }
            ClearStack();
            if (stack.Count != 0) throw new InvalidOperationException("Native stack was modified externally.");
            stackBase = record; nativeStack = stack;
            try
            {
                foreach (var item in overlays)
                {
                    item.RenderType = renderProperty.GetValue(item.Data);
                    item.Render = item.Record.Camera.enabled;
                    item.Listener = item.Record.Entity.Object.TryGetComponent<AudioListener>(out var currentListener) && currentListener.enabled;
                    stackOverlays.Add(item);
                    renderProperty.SetValue(item.Data, Enum.Parse(renderProperty.PropertyType, "Overlay"));
                    stack.Add(item.Record.Camera);
                    item.Record.Camera.enabled = true;
                    var listener = item.Record.Entity.Object.GetComponent<AudioListener>(); if (listener != null) listener.enabled = false;
                }
            }
            catch { ClearStack(); throw; }
        }
        private DynValue Stack(Record record)
        {
            var list = new Table(script); var i = 0;
            if (stackBase == record) foreach (var item in stackOverlays) if (item.Record.Alive) list.Set(++i, item.Record.Entity.Handle);
            return DynValue.NewTable(list);
        }
        private void ClearStack()
        {
            foreach (var item in stackOverlays)
            {
                if (nativeStack != null) nativeStack.Remove(item.Record.Camera);
                if (item.Data != null && item.RenderType != null) item.Data.GetType().GetProperty("renderType")?.SetValue(item.Data, item.RenderType);
                if (item.Record.Camera != null)
                {
                    item.Record.Camera.enabled = item.Render;
                    var listener = item.Record.Entity.Object.GetComponent<AudioListener>(); if (listener != null) listener.enabled = item.Listener;
                }
            }
            stackOverlays.Clear(); nativeStack = null; stackBase = null;
        }
    }
}
