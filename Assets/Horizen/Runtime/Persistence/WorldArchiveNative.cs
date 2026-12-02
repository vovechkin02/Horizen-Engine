using System;
using System.Collections.Generic;
using System.Linq;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Persistence
{
    /// <summary>Portable patches for supported native components and existing authored prefab descendants.</summary>
    internal static class WorldArchiveNative
    {
        private static DynValue Row(Script script, Transform transform, string path)
        {
            var row = new Table(script);
            row.Set("path", DynValue.NewString(path)); row.Set("name", DynValue.NewString(transform.name));
            row.Set("position", Vector(script, transform.localPosition)); row.Set("rotation", Rotation(script, transform.localRotation)); row.Set("scale", Vector(script, transform.localScale));
            row.Set("active", DynValue.NewBoolean(transform.gameObject.activeSelf)); row.Set("layer", DynValue.NewNumber(transform.gameObject.layer));
            var lights = new Table(script);
            foreach (var light in transform.GetComponents<Light>())
            {
                var spec = new Table(script);
                spec.Set("type", DynValue.NewString(light.type.ToString())); spec.Set("enabled", DynValue.NewBoolean(light.enabled));
                spec.Set("color", Vector(script, new Vector3(light.color.r, light.color.g, light.color.b)));
                spec.Set("intensity", DynValue.NewNumber(light.intensity)); spec.Set("range", DynValue.NewNumber(light.range)); spec.Set("spot", DynValue.NewNumber(light.spotAngle));
                spec.Set("shadows", DynValue.NewString(light.shadows.ToString())); spec.Set("shadowStrength", DynValue.NewNumber(light.shadowStrength)); spec.Set("mask", DynValue.NewNumber(light.cullingMask));
                lights.Set(lights.Length + 1, DynValue.NewTable(spec));
            }
            row.Set("lights", DynValue.NewTable(lights));
            var renderers = new Table(script);
            foreach (var renderer in transform.GetComponents<Renderer>())
            {
                var spec = new Table(script); spec.Set("type", DynValue.NewString(renderer.GetType().FullName)); spec.Set("enabled", DynValue.NewBoolean(renderer.enabled));
                renderers.Set(renderers.Length + 1, DynValue.NewTable(spec));
            }
            row.Set("renderers", DynValue.NewTable(renderers));
            return DynValue.NewTable(row);
        }

        internal static DynValue Capture(Script script, GameObject root, Dictionary<Transform, string> tracked, bool prefab)
        {
            var rows = new Table(script);
            void Visit(Transform transform, string path)
            {
                if (rows.Length >= 128) throw new InvalidOperationException("Native patch exceeds 128 transforms.");
                rows.Set(rows.Length + 1, Row(script, transform, path));
                if (!prefab) return;
                for (var i = 0; i < transform.childCount; i++)
                {
                    var child = transform.GetChild(i);
                    if (tracked.ContainsKey(child)) continue;
                    // Stable paths use unique sibling names, not fragile instance IDs or child indices.
                    if (child.name.Length == 0 || child.name.Contains("/") || Enumerable.Range(0, transform.childCount).Count(index => transform.GetChild(index).name == child.name) != 1)
                        throw new InvalidOperationException("Prefab patch requires unique slash-free sibling names.");
                    Visit(child, path.Length == 0 ? child.name : path + "/" + child.name);
                }
            }
            Visit(root.transform, "");
            var result = DynValue.NewTable(rows); Validate(result, prefab); return result;
        }

        private static T EnumField<T>(DynValue value) where T : struct, Enum
        {
            if (!Enum.TryParse<T>(String(value), false, out var result) || !Enum.IsDefined(typeof(T), result)) throw new ArgumentException("Unsupported native enum value.");
            return result;
        }

        internal static void Validate(DynValue input, bool prefab)
        {
            if (input.IsNil()) return;
            var rows = Table(input); WorldArchiveService.Dense(rows, 128);
            if (rows.Length == 0 || !prefab && rows.Length != 1) throw new ArgumentException("Invalid native patch roster.");
            var paths = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 1; i <= rows.Length; i++)
            {
                var row = Table(rows.Get(i)); Keys(row, "path", "name", "position", "rotation", "scale", "active", "layer", "lights", "renderers");
                var path = Text(row.Get("path"), 512);
                if (!paths.Add(path) || (i == 1) != (path.Length == 0) || path.Length != 0 && path.Split('/').Any(segment => segment.Length == 0 || segment == "." || segment == "..")) throw new ArgumentException("Invalid native patch path.");
                String(row.Get("name")); Vector(row.Get("position")); Rotation(row.Get("rotation")); Vector(row.Get("scale")); Boolean(row.Get("active")); Int(row.Get("layer"), 0, 31);
                var lights = Table(row.Get("lights")); WorldArchiveService.Dense(lights, 8);
                foreach (var entry in lights.Pairs)
                {
                    var light = Table(entry.Value); Keys(light, "type", "enabled", "color", "intensity", "range", "spot", "shadows", "shadowStrength", "mask");
                    EnumField<LightType>(light.Get("type")); EnumField<LightShadows>(light.Get("shadows")); Boolean(light.Get("enabled"));
                    var color = Vector(light.Get("color")); if (color.x < 0 || color.y < 0 || color.z < 0 || color.sqrMagnitude > 1000000) throw new ArgumentException("Invalid light color.");
                    Range(light.Get("intensity"), 0, 100000); Range(light.Get("range"), 0, 100000); Range(light.Get("spot"), 0, 180); Range(light.Get("shadowStrength"), 0, 1); Int(light.Get("mask"), int.MinValue, int.MaxValue);
                }
                var renderers = Table(row.Get("renderers")); WorldArchiveService.Dense(renderers, 16);
                if (!prefab && renderers.Length != 0) throw new ArgumentException("Generated renderers require an explicit asset recipe.");
                foreach (var entry in renderers.Pairs) { var renderer = Table(entry.Value); Keys(renderer, "type", "enabled"); String(renderer.Get("type")); Boolean(renderer.Get("enabled")); }
            }
        }

        /// <summary>Matches all authored paths and component types before applying portable values.</summary>
        internal static void Restore(GameObject root, DynValue input, bool prefab)
        {
            if (input.IsNil()) return;
            var rows = Table(input); var targets = new List<(Transform Transform, Table Row)>();
            for (var i = 1; i <= rows.Length; i++)
            {
                var row = Table(rows.Get(i)); var path = row.Get("path").String; var target = root.transform;
                if (path.Length != 0)
                {
                    foreach (var segment in path.Split('/'))
                    {
                        var matches = Enumerable.Range(0, target.childCount).Select(target.GetChild).Where(child => child.name == segment).ToArray();
                        if (matches.Length != 1) throw new InvalidOperationException("Prefab patch path changed: " + path);
                        target = matches[0];
                    }
                    if (target.name != String(row.Get("name"))) throw new InvalidOperationException("Prefab child name changed.");
                }
                var lights = target.GetComponents<Light>(); var renderers = target.GetComponents<Renderer>();
                if (prefab && lights.Length != row.Get("lights").Table.Length || renderers.Length != row.Get("renderers").Table.Length) throw new InvalidOperationException("Prefab component roster changed: " + path);
                for (var index = 0; index < renderers.Length; index++) if (renderers[index].GetType().FullName != row.Get("renderers").Table.Get(index + 1).Table.Get("type").String) throw new InvalidOperationException("Prefab renderer type changed.");
                targets.Add((target, row));
            }
            if (prefab && root.GetComponentsInChildren<Transform>(true).Length != targets.Count) throw new InvalidOperationException("Prefab hierarchy roster changed.");
            foreach (var entry in targets)
            {
                var target = entry.Transform; var row = entry.Row;
                if (target != root.transform)
                {
                    target.SetLocalPositionAndRotation(Vector(row.Get("position")), Rotation(row.Get("rotation"))); target.localScale = Vector(row.Get("scale"));
                    target.gameObject.layer = Int(row.Get("layer"), 0, 31); target.gameObject.SetActive(Boolean(row.Get("active")));
                }
                var lights = target.GetComponents<Light>(); var specs = row.Get("lights").Table;
                for (var index = 0; index < specs.Length; index++)
                {
                    var light = prefab ? lights[index] : target.gameObject.AddComponent<Light>(); var spec = specs.Get(index + 1).Table;
                    light.type = EnumField<LightType>(spec.Get("type")); var color = Vector(spec.Get("color")); light.color = new Color(color.x, color.y, color.z);
                    light.intensity = Number(spec.Get("intensity")); light.range = Number(spec.Get("range")); light.spotAngle = Number(spec.Get("spot")); light.shadows = EnumField<LightShadows>(spec.Get("shadows"));
                    light.shadowStrength = Number(spec.Get("shadowStrength")); light.cullingMask = Int(spec.Get("mask"), int.MinValue, int.MaxValue); light.enabled = Boolean(spec.Get("enabled"));
                }
                var renderers = target.GetComponents<Renderer>();
                for (var index = 0; index < renderers.Length; index++) renderers[index].enabled = Boolean(row.Get("renderers").Table.Get(index + 1).Table.Get("enabled"));
            }
        }
    }
}
