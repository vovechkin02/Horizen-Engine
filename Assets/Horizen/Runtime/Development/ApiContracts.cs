using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using MoonSharp.Interpreter;
using Horizen.Lifetimes;

namespace Horizen.Development
{
    /// <summary>Records argument contracts without retaining dead handles or exposing CLR functions.</summary>
    internal static class ApiContracts
    {
        private static readonly ConditionalWeakTable<Table, Dictionary<string, Entry>> entries =
            new ConditionalWeakTable<Table, Dictionary<string, Entry>>();

        internal static void Record(Table table, string name, int minimum, int maximum, bool enforced)
        {
            var value = table.Get(name);
            if (value.Type != DataType.ClrFunction && value.Type != DataType.Function)
                throw new InvalidOperationException("Only callable members have argument contracts.");
            entries.GetOrCreateValue(table)[name] = new Entry(value, minimum, maximum, enforced);
        }

        internal static void Describe(Table owner, string name, DynValue value, Table result)
        {
            result.Set("kind", DynValue.NewString(value.Type == DataType.ClrFunction ? "native" : "lua"));
            if (!entries.TryGetValue(owner, out var members) || !members.TryGetValue(name, out var entry) || !SameCallable(entry.Value, value))
            {
                result.Set("arityKnown", DynValue.False);
                return;
            }
            result.Set("arityKnown", DynValue.True);
            result.Set("minArgs", DynValue.NewNumber(entry.Minimum));
            result.Set("maxArgs", DynValue.NewNumber(entry.Maximum));
            result.Set("arityEnforced", DynValue.NewBoolean(entry.Enforced));
            if (ExecutionPolicy.TryDescribe(owner, name, out var allowDuringShutdown))
            {
                result.Set("permission", DynValue.NewString("globalLifecycle"));
                result.Set("allowedDuringShutdown", DynValue.NewBoolean(allowDuringShutdown));
            }
        }

        private static bool SameCallable(DynValue first, DynValue second)
        {
            if (first.Type != second.Type) return false;
            if (first.Type == DataType.ClrFunction) return ReferenceEquals(first.Callback, second.Callback);
            if (first.Type == DataType.Function) return ReferenceEquals(first.Function, second.Function);
            return false;
        }

        private sealed class Entry
        {
            internal readonly DynValue Value;
            internal readonly int Minimum, Maximum;
            internal readonly bool Enforced;

            internal Entry(DynValue value, int minimum, int maximum, bool enforced)
            {
                Value = value;
                Minimum = minimum;
                Maximum = maximum;
                Enforced = enforced;
            }
        }
    }
}
