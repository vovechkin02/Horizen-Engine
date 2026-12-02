using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Entities;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay.Behaviors.Graphs
{
    /// <summary>Explicit game-provided stable identifiers; never persists Unity IDs or Lua handles.</summary>
    internal sealed class StableEntityReferences
    {
        private readonly Script script;
        private readonly Dictionary<string, EntityRecord> records = new Dictionary<string, EntityRecord>(StringComparer.Ordinal);
        private readonly Dictionary<GameObject, string> keys = new Dictionary<GameObject, string>();

        internal StableEntityReferences(Script script, EntityService entities, DynValue input)
        {
            this.script = script;
            var table = Table(input);
            if (table.MetaTable != null || table.Pairs.Count() > 256) throw new ScriptRuntimeException("Expected at most 256 stable entity references.");
            foreach (var pair in table.Pairs)
            {
                var key = String(pair.Key);
                if (string.IsNullOrWhiteSpace(key) || key.Length > 96) throw new ScriptRuntimeException("Invalid stable entity key.");
                var record = entities.Resolve(pair.Value);
                if (!records.TryAdd(key, record) || !keys.TryAdd(record.Object, key)) throw new ScriptRuntimeException("Stable entity references must be unique.");
            }
        }

        internal static bool Supported(Type type) => type == typeof(GameObject) || type == typeof(Transform) || type == typeof(List<GameObject>) || type == typeof(List<Transform>);

        internal string Key(GameObject value)
        {
            if (value == null || !keys.TryGetValue(value, out var key) || !records[key].Alive) throw new ScriptRuntimeException("Missing stable entity reference.");
            return key;
        }

        internal EntityRecord Resolve(string key)
        {
            if (!records.TryGetValue(key, out var record) || !record.Alive) throw new ScriptRuntimeException("Unresolved stable entity key: " + key);
            return record;
        }

        internal DynValue Encode(Type type, object value)
        {
            if (type == typeof(GameObject)) return value is GameObject obj && obj != null ? DynValue.NewString(Key(obj)) : DynValue.Nil;
            if (type == typeof(Transform)) return value is Transform transform && transform != null ? DynValue.NewString(Key(transform.gameObject)) : DynValue.Nil;
            var list = new Table(script);
            var index = 0;
            if (type == typeof(List<GameObject>) && value is List<GameObject> objects)
                foreach (var item in objects) list.Set(++index, DynValue.NewString(Key(item)));
            else if (type == typeof(List<Transform>) && value is List<Transform> transforms)
                foreach (var item in transforms) list.Set(++index, DynValue.NewString(Key(item == null ? null : item.gameObject)));
            else throw new ScriptRuntimeException("Missing entity list.");
            if (index > 128) throw new ScriptRuntimeException("Stable reference list exceeds 128 entries.");
            return DynValue.NewTable(list);
        }

        internal DynValue Decode(Type type, DynValue value)
        {
            if (type == typeof(GameObject) || type == typeof(Transform)) return value.IsNil() ? DynValue.Nil : Resolve(String(value)).Handle;
            var list = Table(value);
            if (list.MetaTable != null || list.Length > 128 || list.Pairs.Count() != list.Length) throw new ScriptRuntimeException("Invalid stable reference list.");
            var result = new Table(script);
            for (var i = 1; i <= list.Length; i++) result.Set(i, Resolve(String(list.Get(i))).Handle);
            return DynValue.NewTable(result);
        }
    }
}
