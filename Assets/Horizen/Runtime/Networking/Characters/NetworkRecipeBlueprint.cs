using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using Horizen.Characters.Construction;
using Horizen.Persistence;
using MoonSharp.Interpreter;
using static Horizen.Entities.LuaValues;

namespace Horizen.Networking.Characters
{
    /// <summary>Detached server construction plan and bounded observer-safe recipe description.</summary>
    internal sealed class NetworkRecipeBlueprint
    {
        internal const int MaximumPublicBytes = 18000;
        internal const int MaximumPrivateBytes = 65536;
        internal const int ChunkBytes = 3000;
        internal const int MaximumChunks = MaximumPublicBytes / ChunkBytes;
        internal readonly Table Data;
        internal readonly string Carrier;
        internal readonly DynValue Character;
        internal readonly Table Items, Stacks, Attributes;
        internal readonly byte[] PublicBytes;
        internal readonly bool HasInventory;
        internal readonly int ModelIndex;

        private NetworkRecipeBlueprint(Table data, string carrier, DynValue character, Table items, Table stacks, Table attributes, byte[] publicBytes, bool hasInventory, int modelIndex)
        {
            Data = data; Carrier = carrier; Character = character; Items = items; Stacks = stacks; Attributes = attributes; PublicBytes = publicBytes; HasInventory = hasInventory; ModelIndex = modelIndex;
        }

        internal static NetworkRecipeBlueprint Parse(Script script, DynValue input)
        {
            var bytes = LuaDataCodec.Encode(input);
            if (bytes.Length > MaximumPrivateBytes) throw new ArgumentException("Blueprint exceeds 64 KiB.");
            var data = Table(LuaDataCodec.Decode(script, bytes));
            Keys(data, "schema", "carrier", "character", "items", "stacks", "attributes", "modelIndex");
            if (data.Get("schema").Type != DataType.Number || data.Get("schema").Number != 1) throw new ArgumentException("Unsupported network recipe schema.");
            var carrier = String(data.Get("carrier"));
            if (carrier.Length == 0 || carrier.Length > 96) throw new ArgumentException("Invalid carrier key.");
            var character = data.Get("character");
            var parsed = CharacterRecipe.Parse(script, character);
            if (parsed.Definition == null || parsed.Definition.controller == "player" || !parsed.Definition.active || parsed.Custom.Count != 0)
                throw new ArgumentException("Expected an active generated AI/Lua character recipe without custom native capabilities.");
            var selected = data.Get("modelIndex");
            var modelIndex = selected.IsNil() ? 0 : Gameplay.StageNineValues.Integer(selected, 1, Math.Max(1, parsed.Definition.ModelList().Length));
            if (modelIndex > parsed.Definition.ModelList().Length) throw new ArgumentException("Model index requires a generated model.");
            var items = Rows(script, data.Get("items"), 16);
            var stacks = Rows(script, data.Get("stacks"), 32);
            if ((items.Length != 0 || stacks.Length != 0) && !parsed.Definition.inventory) throw new ArgumentException("Loadout requires a native inventory.");
            var owned = new Horizen.Characters.Inventory.ItemInstanceIdentity.Roster();
            var publicItems = new Table(script);
            for (var i = 1; i <= items.Length; i++)
            {
                var row = Table(items.Get(i));
                Keys(row, "schema", "options", "definitions", "state");
                if (row.Get("schema").Type != DataType.Number || row.Get("schema").Number != 1) throw new ArgumentException("Unsupported item recipe schema.");
                var options = Table(row.Get("options"));
                owned.AddItem(Item(options.Get("definition")), row);
                if (!options.Get("dropPrefab").IsNil()) throw new ArgumentException("Server-local generated equipment cannot create native world drops.");
                var dependencies = Rows(script, row.Get("definitions"), 9);
                if (dependencies.Length == 0) throw new ArgumentException("Missing item dependencies.");
                var seen = new HashSet<uint>();
                for (var j = 1; j <= dependencies.Length; j++)
                    if (!seen.Add(Item(Table(dependencies.Get(j)).Get("id")))) throw new ArgumentException("Duplicate item dependency.");
                if (!seen.Contains(Item(options.Get("definition")))) throw new ArgumentException("Missing primary item definition.");
                // State, including clip and item attributes, is not sent to observers.
                var visible = Table(LuaDataCodec.Copy(script, items.Get(i)));
                visible.Set("state", DynValue.Nil);
                visible.Get("options").Table.Set("instanceId", DynValue.Nil);
                publicItems.Set(i, DynValue.NewTable(visible));
            }
            for (var i = 1; i <= stacks.Length; i++)
            {
                var row = Table(stacks.Get(i)); Keys(row, "definition", "amount");
                owned.AddStack(Item(Table(row.Get("definition")).Get("id")));
                var amountValue = row.Get("amount");
                if (amountValue.Type != DataType.Number) throw new ArgumentException("Invalid reserve amount.");
                var amount = amountValue.Number;
                if (double.IsNaN(amount) || double.IsInfinity(amount) || amount < 1 || amount > 1000000 || Math.Truncate(amount) != amount) throw new ArgumentException("Invalid reserve stack amount.");
            }
            var attributes = Rows(script, data.Get("attributes"), 32);
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 1; i <= attributes.Length; i++)
            {
                var row = Table(attributes.Get(i)); Keys(row, "name", "min", "max", "value");
                var name = String(row.Get("name"));
                var min = Number(row.Get("min")); var max = Number(row.Get("max")); var current = Number(row.Get("value"));
                if (name.Length > 128 || !names.Add(name) || min > max || current < min || current > max) throw new ArgumentException("Invalid checkpoint attribute.");
            }
            var publicData = new Table(script);
            publicData.Set("schema", DynValue.NewNumber(1));
            publicData.Set("carrier", DynValue.NewString(carrier));
            publicData.Set("character", LuaDataCodec.Copy(script, character));
            publicData.Set("items", DynValue.NewTable(publicItems));
            var publicBytes = LuaDataCodec.Encode(DynValue.NewTable(publicData));
            if (publicBytes.Length > MaximumPublicBytes) throw new ArgumentException("Public recipe exceeds 18000 bytes.");
            return new NetworkRecipeBlueprint(data, carrier, character, items, stacks, attributes, publicBytes, parsed.Definition.inventory, modelIndex);
        }

        internal static string Digest(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(bytes));
        }

        private static Table Rows(Script script, DynValue value, int max)
        {
            var table = value.IsNil() ? new Table(script) : Table(value);
            if (table.MetaTable != null || table.Length > max || table.Pairs.Count() != table.Length) throw new ArgumentException("Invalid dense recipe list.");
            return table;
        }

        private static uint Item(DynValue value)
        {
            if (value.Type != DataType.Number) throw new ArgumentException("Expected item ID.");
            var id = value.Number;
            if (double.IsNaN(id) || double.IsInfinity(id) || id < 1 || id > uint.MaxValue || Math.Truncate(id) != id) throw new ArgumentException("Expected a portable nonzero uint item ID.");
            return (uint)id;
        }

        private static void Keys(Table table, params string[] allowed)
        {
            if (table.MetaTable != null || table.Pairs.Any(pair => pair.Key.Type != DataType.String || !allowed.Contains(pair.Key.String)))
                throw new ArgumentException("Unknown recipe field.");
        }
    }
}
