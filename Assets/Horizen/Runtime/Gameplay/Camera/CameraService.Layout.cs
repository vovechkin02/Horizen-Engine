using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Networking;
using Horizen.Presentation;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay.Cameras
{
    internal sealed partial class CameraService
    {
        private readonly List<(Record Camera, Rect Original)> layout = new List<(Record, Rect)>();
        private readonly Dictionary<Record, (EntityRecord Target, Vector3 Offset, Vector3 Aim)> trackers = new Dictionary<Record, (EntityRecord, Vector3, Vector3)>();

        /// <summary>Registers explicit local rendering layouts without changing native UCC possession.</summary>
        private void RegisterLayouts(Table module)
        {
            Bind(module, "setLayout", 2, 3, a =>
            {
                ExecutionPolicy.RequireGlobalMutation("Camera.setLayout");
                SetLayout(Table(a[0]), String(a[1]), a.Count == 3 ? StageNineValues.Integer(a[2], 0, 4) : 1);
                return DynValue.Nil;
            });
            Bind(module, "clearLayout", 0, 0, a =>
            {
                ExecutionPolicy.RequireGlobalMutation("Camera.clearLayout");
                ClearLayout();
                return DynValue.Nil;
            });
            Bind(module, "getRendering", 0, 0, a =>
            {
                var result = new Table(script);
                var index = 0;
                foreach (var record in cameras.Values.OrderBy(record => record.Entity.Id))
                    if (record.Alive && record.Camera.isActiveAndEnabled) result.Set(++index, record.Entity.Handle);
                return DynValue.NewTable(result);
            });
        }

        /// <summary>Creates a nonoverlapping same-display layout of two to four owned base cameras.</summary>
        private void SetLayout(Table list, string mode, int listener)
        {
            if (list.MetaTable != null || list.Length < 2 || list.Length > 4 || list.Pairs.Count() != list.Length || listener > list.Length)
                throw new ArgumentException("Expected two to four distinct cameras and a valid listener index (zero disables audio). ");
            if (mode != "horizontal" && mode != "vertical" && mode != "grid") throw new ArgumentException("Unknown camera layout.");
            var records = new List<Record>();
            for (var i = 1; i <= list.Length; i++)
            {
                var record = Resolve(list.Get(i));
                if (!record.Entity.Owned || !record.Entity.Object.activeInHierarchy || records.Contains(record) || record.Camera.targetTexture != null)
                    throw new InvalidOperationException("Layout requires distinct active owned screen cameras.");
                NetworkAuthority.RequireLocalHierarchy(record.Entity.Object);
                if (records.Count > 0 && record.Camera.targetDisplay != records[0].Camera.targetDisplay)
                    throw new InvalidOperationException("Layout cameras must target the same display.");
                // Authored overlay cameras are not independent screen cameras.
                var type = Type.GetType("UnityEngine.Rendering.Universal.UniversalAdditionalCameraData, Unity.RenderPipelines.Universal.Runtime");
                var data = type == null ? null : record.Camera.GetComponent(type);
                if (data != null && type.GetProperty("renderType")?.GetValue(data)?.ToString() == "Overlay")
                    throw new InvalidOperationException("URP overlay cameras cannot be layout members.");
                records.Add(record);
            }
            ClearStack();
            ClearLayout();
            foreach (var record in cameras.Values) if (record.Alive) SetRender(record, false);
            active = records[0];
            var layoutListener = listener == 0 ? null : records[listener - 1];
            for (var i = 0; i < records.Count; i++)
            {
                var record = records[i];
                layout.Add((record, record.Camera.rect));
                var columns = mode == "horizontal" ? records.Count : mode == "vertical" ? 1 : 2;
                var rows = (records.Count + columns - 1) / columns;
                record.Camera.rect = new Rect((float)(i % columns) / columns, 1f - (float)(i / columns + 1) / rows, 1f / columns, 1f / rows);
                record.Camera.enabled = true;
                var audio = record.Entity.Object.GetComponent<AudioListener>();
                if (audio != null) audio.enabled = record == layoutListener;
            }
        }

        private void ClearLayout()
        {
            if (layout.Count == 0) return;
            foreach (var entry in layout.ToArray()) if (entry.Camera != active && entry.Camera.Input != null) Detach(entry.Camera);
            foreach (var entry in layout)
            {
                if (entry.Camera.Camera == null) continue;
                entry.Camera.Camera.rect = entry.Original;
                SetRender(entry.Camera, false);
            }
            layout.Clear();
            if (active != null) active.LocalPossession = false;
            if (active?.Alive == true && active.Entity.Object.activeInHierarchy) SetRender(active, true);
        }

        private DynValue Viewport(Record record)
        {
            var rect = record.Camera.rect;
            var value = new Table(script);
            value.Set("x", DynValue.NewNumber(rect.x)); value.Set("y", DynValue.NewNumber(rect.y));
            value.Set("width", DynValue.NewNumber(rect.width)); value.Set("height", DynValue.NewNumber(rect.height));
            return DynValue.NewTable(value);
        }

        /// <summary>Local generic camera tracking; does not attach a native look source to the target.</summary>
        private void TrackEntity(Record record, EntityRecord target, Table options)
        {
            if (record.Controller != null || !record.Entity.Owned || target == record.Entity || target.Object.transform.IsChildOf(record.Entity.Object.transform))
                throw new InvalidOperationException("Tracking requires an owned generic camera and an independent target.");
            NetworkAuthority.RequireLocalHierarchy(record.Entity.Object);
            PresentationResources.Keys(options, "offset", "aimOffset");
            var offset = options.Get("offset").IsNil() ? new Vector3(0, 2, -4) : Vector(options.Get("offset"));
            var aim = options.Get("aimOffset").IsNil() ? new Vector3(0, 1, 0) : Vector(options.Get("aimOffset"));
            if (offset.sqrMagnitude > 10000 || aim.sqrMagnitude > 10000 || (offset - aim).sqrMagnitude < 0.00001f)
                throw new ArgumentException("Invalid tracking offsets.");
            trackers[record] = (target, offset, aim);
        }

        private void PollLayouts()
        {
            if (layout.Any(entry => !entry.Camera.Alive || !entry.Camera.Camera.isActiveAndEnabled || entry.Camera.Camera.targetTexture != null)) ClearLayout();
            foreach (var pair in trackers.ToArray())
            {
                var record = pair.Key;
                var track = pair.Value;
                if (!record.Alive || !track.Target.Alive || (NetworkAuthority.IsNetworked(record.Entity.Object) || NetworkAuthority.IsRecipeSimulation(record.Entity.Object))) { trackers.Remove(record); continue; }
                var target = track.Target.Object.transform;
                var position = target.position + target.rotation * track.Offset;
                var direction = target.position + target.rotation * track.Aim - position;
                if (direction.sqrMagnitude > 0.00001f && Vector3.Cross(direction, target.up).sqrMagnitude > 0.00001f)
                    record.Entity.Object.transform.SetPositionAndRotation(position, Quaternion.LookRotation(direction, target.up));
            }
        }
    }
}
