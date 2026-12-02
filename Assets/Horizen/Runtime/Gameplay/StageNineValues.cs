using System;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay
{
    /// <summary>Shared validation and value conversion for Stage 9 adapters.</summary>
    internal static class StageNineValues
    {
        internal static int Integer(DynValue value, int min, int max)
        {
            if (value.Type != DataType.Number || double.IsNaN(value.Number) || value.Number < min || value.Number > max || Math.Truncate(value.Number) != value.Number)
                throw new ScriptRuntimeException("Expected an integer in range.");
            return (int)value.Number;
        }
        internal static float Positive(DynValue value, float max, bool allowZero = false)
        {
            var number = Number(value);
            if (number < 0 || (!allowZero && number == 0) || number > max) throw new ScriptRuntimeException("Number outside permitted range.");
            return number;
        }
        internal static Vector3 Direction(DynValue value)
        {
            var vector = Vector(value);
            if (vector.sqrMagnitude < 0.000001f || float.IsInfinity(vector.sqrMagnitude)) throw new ScriptRuntimeException("Expected a finite nonzero direction.");
            return vector.normalized;
        }
        internal static DynValue Ray(Script script, Ray ray)
        {
            var table = new Table(script);
            table.Set("origin", Vector(script, ray.origin)); table.Set("direction", Vector(script, ray.direction));
            return DynValue.NewTable(table);
        }
    }
}
