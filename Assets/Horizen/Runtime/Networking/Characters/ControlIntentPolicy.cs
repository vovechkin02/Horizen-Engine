using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Gameplay;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Networking.Characters
{
    /// <summary>Server-authored capability allowlist for one logical possession. No client selects an avatar or native type.</summary>
    internal sealed class ControlIntentPolicy
    {
        internal bool Look, Aim, RequireIdentity;
        internal float CollectRadius;
        internal int CollectMask = -1;
        internal readonly HashSet<(int Slot, int Action)> Combat = new HashSet<(int, int)>();
        internal readonly HashSet<int> Abilities = new HashSet<int>();
        internal readonly HashSet<(uint Id, int Group)> Equipment = new HashSet<(uint, int)>();

        internal static void Keys(Table table, params string[] keys)
        {
            if (table.MetaTable != null || table.Pairs.Any(p => p.Key.Type != DataType.String || !keys.Contains(p.Key.String)))
                throw new ArgumentException("Unexpected control field.");
        }
        private static IEnumerable<DynValue> Entries(DynValue value)
        {
            if (value.IsNil()) yield break;
            var table = Table(value);
            if (table.MetaTable != null || table.Length > 32 || table.Pairs.Count() != table.Length)
                throw new ArgumentException("Expected up to 32 dense allowlist entries.");
            for (var i = 1; i <= table.Length; i++) yield return table.Get(i);
        }
        private static bool Flag(Table table, string name) => !table.Get(name).IsNil() && Boolean(table.Get(name));
        internal static int Index(DynValue value) => StageNineValues.Integer(value, 0, 127);
        internal static uint Item(DynValue value)
        {
            if (value.Type != DataType.Number || double.IsNaN(value.Number) || value.Number < 0 || value.Number > uint.MaxValue || Math.Truncate(value.Number) != value.Number)
                throw new ArgumentException("Expected native item ID.");
            return (uint)value.Number;
        }
        internal static ControlIntentPolicy Parse(Table options)
        {
            Keys(options, "look", "aim", "combat", "abilities", "equipment", "collectRadius", "collectMask", "requireIdentity");
            var result = new ControlIntentPolicy { Look = Flag(options, "look"), Aim = Flag(options, "aim"), RequireIdentity = Flag(options, "requireIdentity") };
            if (!options.Get("collectRadius").IsNil()) result.CollectRadius = StageNineValues.Positive(options.Get("collectRadius"), 5, true);
            if (!options.Get("collectMask").IsNil()) result.CollectMask = StageNineValues.Integer(options.Get("collectMask"), int.MinValue, int.MaxValue);
            foreach (var value in Entries(options.Get("combat")))
            {
                var row = Table(value); Keys(row, "slot", "action");
                if (!result.Combat.Add((Index(row.Get("slot")), Index(row.Get("action"))))) throw new ArgumentException("Duplicate combat permission.");
            }
            foreach (var value in Entries(options.Get("abilities")))
                if (!result.Abilities.Add(StageNineValues.Integer(value, 1, 1024) - 1)) throw new ArgumentException("Duplicate ability permission.");
            foreach (var value in Entries(options.Get("equipment")))
            {
                var row = Table(value); Keys(row, "id", "group");
                if (!result.Equipment.Add((Item(row.Get("id")), Index(row.Get("group"))))) throw new ArgumentException("Duplicate equipment permission.");
            }
            return result;
        }
        internal static Vector3 LookDirection(DynValue value)
        {
            var table = Table(value); Keys(table, "x", "y", "z");
            var vector = Vector(value);
            if (vector.sqrMagnitude < 0.25f || vector.sqrMagnitude > 4) throw new ArgumentException("Expected approximately unit look direction.");
            return vector.normalized;
        }
    }
}
