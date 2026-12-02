using System;
using System.Collections.Generic;
using Horizen.Assets;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Presentation
{
    /// <summary>Shared validation and transactional ownership for presentation resources.</summary>
    internal sealed class PresentationResources
    {
        internal readonly Graphics.RuntimeTextures Textures;
        internal readonly Script Script;
        internal readonly AssetService Assets;
        internal readonly LuaScheduler Scheduler;
        internal readonly Func<CallbackArguments, int, ResourceScope> Scope;

        internal PresentationResources(Script script, AssetService assets, LuaScheduler scheduler, Func<CallbackArguments, int, ResourceScope> scope)
        {
            Script = script;
            Assets = assets;
            Scheduler = scheduler;
            Scope = scope;
            Textures = new Graphics.RuntimeTextures(this);
        }

        internal Table Module(string name)
        {
            var table = new Table(Script);
            Script.Globals.Set(name, DynValue.NewTable(table));
            return table;
        }

        /// <summary>Loads independent leases and rolls back the entire child scope on failure or cancellation.</summary>
        internal DynValue Load(ResourceScope owner, string name, IReadOnlyList<(string Address, string Type)> requests, Func<ResourceScope, object[], DynValue> create)
        {
            var lifetime = owner.CreateChild(name);
            var success = false;
            try
            {
                var operations = new List<LuaOperation>();
                foreach (var request in requests) operations.Add(Assets.Load(request.Address, request.Type, lifetime));
                return Scheduler.Token(Scheduler.CreateOperation(lifetime, operation =>
                {
                    var results = new object[operations.Count];
                    for (var i = 0; i < operations.Count; i++)
                    {
                        if (!operations[i].IsDone) return;
                        if (operations[i].Error != null) throw new InvalidOperationException(operations[i].Error);
                        results[i] = Assets.Resolve(operations[i].Result).Value;
                    }
                    var result = create(lifetime, results);
                    success = true;
                    operation.Complete(result);
                }, () => { if (!success) lifetime.Dispose(); }));
            }
            catch { lifetime.Dispose(); throw; }
        }

        internal static void Keys(Table table, params string[] names)
        {
            if (table.MetaTable != null) throw new ScriptRuntimeException("Expected a plain options table.");
            foreach (var pair in table.Pairs)
                if (pair.Key.Type != DataType.String || Array.IndexOf(names, pair.Key.String) < 0)
                    throw new ScriptRuntimeException("Unexpected option: " + pair.Key);
        }

        internal static string Text(DynValue value, int limit = 4096)
        {
            if (value.Type != DataType.String || value.String.Length > limit) throw new ScriptRuntimeException("Expected bounded text.");
            return value.String;
        }

        internal static float Range(DynValue value, float min, float max)
        {
            var number = Number(value);
            if (number < min || number > max) throw new ScriptRuntimeException($"Number must be between {min} and {max}.");
            return number;
        }

        internal static int Int(DynValue value, int min, int max)
        {
            if (value.Type != DataType.Number || double.IsNaN(value.Number) || value.Number < min || value.Number > max || Math.Truncate(value.Number) != value.Number)
                throw new ScriptRuntimeException("Expected a bounded integer.");
            return (int)value.Number;
        }

        internal static float Optional(Table table, string key, float fallback, float min, float max) => table.Get(key).IsNil() ? fallback : Range(table.Get(key), min, max);
        internal static bool OptionalBool(Table table, string key, bool fallback) => table.Get(key).IsNil() ? fallback : Boolean(table.Get(key));
        internal static Color ParseColor(DynValue value)
        {
            if (value.Type == DataType.String && ColorUtility.TryParseHtmlString(value.String, out var color)) return color;
            var table = Table(value);
            Keys(table, "r", "g", "b", "a");
            return new Color(Range(table.Get("r"), 0, 1), Range(table.Get("g"), 0, 1), Range(table.Get("b"), 0, 1), Optional(table, "a", 1, 0, 1));
        }
        internal DynValue ColorValue(Color color)
        {
            var table = new Table(Script);
            table.Set("r", DynValue.NewNumber(color.r)); table.Set("g", DynValue.NewNumber(color.g));
            table.Set("b", DynValue.NewNumber(color.b)); table.Set("a", DynValue.NewNumber(color.a));
            return DynValue.NewTable(table);
        }
        internal static void Destroy(UnityEngine.Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(value);
            else UnityEngine.Object.DestroyImmediate(value);
        }
        internal sealed class Cleanup : IDisposable
        {
            private Action action;
            internal Cleanup(Action action) => this.action = action;
            public void Dispose() { var release = action; action = null; release?.Invoke(); }
        }
    }
}
