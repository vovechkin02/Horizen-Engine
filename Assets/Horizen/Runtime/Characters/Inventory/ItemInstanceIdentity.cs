using System;
using System.Collections.Generic;
using System.Linq;
using MoonSharp.Interpreter;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters.Inventory
{
    /// <summary>Validates portable physical-item identities independently of native asset loading.</summary>
    internal static class ItemInstanceIdentity
    {
        internal static string Read(DynValue value)
        {
            if (value.IsNil()) return null;
            var key = String(value);
            if (key.Length > 96 || !key.All(c => c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-' || c == '_' || c == '.'))
                throw new ArgumentException("Invalid item instance ID. Use 1–96 ASCII letters, numbers, dots, underscores or hyphens.");
            return key;
        }

        internal static int Amount(Table options) => options.Get("amount").IsNil() ? 1 : Integer(options.Get("amount"), 1, 1000000);

        private static int Integer(DynValue value, int min, int max)
        {
            if (value.Type != DataType.Number || double.IsNaN(value.Number) || value.Number < min || value.Number > max || value.Number != Math.Truncate(value.Number))
                throw new ArgumentException("Invalid portable item quantity or slot.");
            return (int)value.Number;
        }

        internal static void ValidateOption(Table options)
        {
            if (Read(options.Get("instanceId")) != null && (Amount(options) != 1 || !options.Get("dropPrefab").IsNil()))
                throw new ArgumentException("Identified items have quantity one and cannot use native definition-only drops.");
        }

        /// <summary>Accepts legacy single-recipe definitions or distinct identified one-per-slot items, never both.</summary>
        internal sealed class Roster
        {
            private readonly Dictionary<uint, bool> definitions = new Dictionary<uint, bool>();
            private readonly HashSet<(uint, int)> slots = new HashSet<(uint, int)>();
            private readonly HashSet<string> identities = new HashSet<string>(StringComparer.Ordinal);

            internal void AddItem(uint definition, Table recipe)
            {
                var options = Table(recipe.Get("options"));
                ValidateOption(options);
                var key = Read(options.Get("instanceId"));
                var slot = Integer(options.Get("slot"), 0, 127);
                if (!slots.Add((definition, slot)) || key != null && !identities.Add(key)) throw new ArgumentException("Duplicate physical item slot or instance ID.");
                if (definitions.TryGetValue(definition, out var identified) && (!identified || key == null)) throw new ArgumentException("Repeated definitions require distinct identified items in distinct slots.");
                definitions[definition] = key != null;
                if (!recipe.Get("state").IsNil())
                {
                    var state = Table(recipe.Get("state"));
                    if (Read(state.Get("instanceId")) != key || state.Get("definitionId").Type != DataType.Number || state.Get("definitionId").Number != definition || Integer(state.Get("slot"), 0, 127) != slot || Integer(state.Get("amount"), 1, 1000000) != Amount(options))
                        throw new ArgumentException("Item state does not match its portable instance identity.");
                }
            }

            internal void AddStack(uint definition)
            {
                if (definitions.ContainsKey(definition)) throw new ArgumentException("Duplicate item or reserve stack definition.");
                definitions.Add(definition, false);
            }
        }
    }
}
