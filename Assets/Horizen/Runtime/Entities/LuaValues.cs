using System;
using Horizen.Development;
using Horizen.Lifetimes;
using MoonSharp.Interpreter;
using UnityEngine;

namespace Horizen.Entities
{
    /// <summary>Validates and converts Lua values without exposing Unity userdata.</summary>
    internal static class LuaValues
    {
        internal static string String(DynValue value)
        {
            if (value.Type != DataType.String || string.IsNullOrWhiteSpace(value.String) || value.String.Length > 512)
                throw new ScriptRuntimeException("Expected a nonempty string of at most 512 characters.");
            return value.String;
        }

        internal static float Number(DynValue value)
        {
            if (value.Type != DataType.Number || double.IsNaN(value.Number) || double.IsInfinity(value.Number) || Math.Abs(value.Number) > float.MaxValue)
                throw new ScriptRuntimeException("Expected a finite number.");
            return (float)value.Number;
        }

        internal static bool Boolean(DynValue value)
        {
            if (value.Type != DataType.Boolean) throw new ScriptRuntimeException("Expected a boolean.");
            return value.Boolean;
        }

        internal static Table Table(DynValue value)
        {
            if (value.Type != DataType.Table) throw new ScriptRuntimeException("Expected a table.");
            return value.Table;
        }

        internal static Vector3 Vector(DynValue value)
        {
            var table = Table(value);
            return new Vector3(Number(table.Get("x")), Number(table.Get("y")), Number(table.Get("z")));
        }

        internal static Quaternion Rotation(DynValue value)
        {
            var table = Table(value);
            var rotation = new Quaternion(Number(table.Get("x")), Number(table.Get("y")), Number(table.Get("z")), Number(table.Get("w")));
            var length = Quaternion.Dot(rotation, rotation);
            if (length < 0.000001f || float.IsInfinity(length)) throw new ScriptRuntimeException("Invalid quaternion.");
            return rotation.normalized;
        }

        internal static DynValue Vector(Script script, Vector3 value)
        {
            var table = new Table(script);
            table.Set("x", DynValue.NewNumber(value.x));
            table.Set("y", DynValue.NewNumber(value.y));
            table.Set("z", DynValue.NewNumber(value.z));
            return DynValue.NewTable(table);
        }

        internal static DynValue Rotation(Script script, Quaternion value)
        {
            var table = Vector(script, new Vector3(value.x, value.y, value.z));
            table.Table.Set("w", DynValue.NewNumber(value.w));
            return table;
        }

        internal static void Bind(Table table, string name, int min, int max, Func<CallbackArguments, DynValue> callback)
            => Bind(table, name, min, max, (context, args) => callback(args));

        /// <summary>Registers a native callback that needs the actual Lua calling context.</summary>
        internal static void Bind(Table table, string name, int min, int max, Func<ScriptExecutionContext, CallbackArguments, DynValue> callback)
        {
            table.Set(name, DynValue.NewCallback((context, args) =>
            {
                try
                {
                    ExecutionPolicy.CheckBinding(table, name);
                    if (args.Count < min || args.Count > max) throw new ScriptRuntimeException($"{name}: incorrect number of arguments.");
                    return callback(context, args);
                }
                catch (ScriptRuntimeException) { throw; }
                catch (Exception exception) { throw new ScriptRuntimeException(exception.Message); }
            }, name));
            ApiContracts.Record(table, name, min, max, true);
        }
    }
}
