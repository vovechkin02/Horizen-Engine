using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MoonSharp.Interpreter;

namespace Horizen.Persistence
{
    /// <summary>Portable, versioned plain Lua data encoding. Independent of the network protocol.</summary>
    public static class LuaDataCodec
    {
        public const int MaximumBytes = 1024 * 1024;
        private const int MaximumString = 65536;
        private const int MaximumEntries = 4096;
        private const int MaximumDepth = 24;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        public static byte[] Encode(DynValue value)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Utf8, true);
            writer.Write((byte)1);
            var budget = 32768;
            Write(writer, value, 0, new HashSet<Table>(), ref budget);
            writer.Flush();
            return stream.ToArray();
        }

        public static DynValue Decode(Script script, byte[] bytes)
        {
            if (bytes == null || bytes.Length < 2 || bytes.Length > MaximumBytes) throw new InvalidDataException("Invalid data size.");
            using var stream = new MemoryStream(bytes, false);
            using var reader = new BinaryReader(stream, Utf8, true);
            if (reader.ReadByte() != 1) throw new InvalidDataException("Unsupported data format.");
            var budget = 32768;
            var result = Read(script, reader, 0, ref budget);
            if (stream.Position != stream.Length) throw new InvalidDataException("Trailing data.");
            return result;
        }

        public static DynValue Copy(Script script, DynValue value) => Decode(script, Encode(value));

        private static void Budget(int depth, ref int remaining)
        {
            if (depth > MaximumDepth || --remaining < 0) throw new InvalidDataException("Data exceeds structural limits.");
        }

        private static void WriteText(BinaryWriter writer, string value, int maximum)
        {
            var bytes = Utf8.GetBytes(value);
            if (bytes.Length > maximum || writer.BaseStream.Length + bytes.Length + 4 > MaximumBytes) throw new InvalidDataException("Data text exceeds size limit.");
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static string ReadText(BinaryReader reader, int maximum)
        {
            var length = reader.ReadInt32();
            if (length < 0 || length > maximum || length > reader.BaseStream.Length - reader.BaseStream.Position) throw new InvalidDataException("Invalid text length.");
            return Utf8.GetString(reader.ReadBytes(length));
        }

        private static bool Index(DynValue key) => key.Type == DataType.Number && key.Number >= 1 && key.Number <= int.MaxValue && Math.Truncate(key.Number) == key.Number;

        private static void Write(BinaryWriter writer, DynValue value, int depth, HashSet<Table> path, ref int budget)
        {
            Budget(depth, ref budget);
            switch (value.Type)
            {
                case DataType.Nil: case DataType.Void: writer.Write((byte)0); break;
                case DataType.Boolean: writer.Write(value.Boolean ? (byte)2 : (byte)1); break;
                case DataType.Number:
                    if (double.IsNaN(value.Number) || double.IsInfinity(value.Number)) throw new InvalidDataException("Nonfinite number.");
                    writer.Write((byte)3); writer.Write(value.Number); break;
                case DataType.String: writer.Write((byte)4); WriteText(writer, value.String, MaximumString); break;
                case DataType.Table:
                    if (value.Table.MetaTable != null || !path.Add(value.Table)) throw new InvalidDataException("Metatables and cycles cannot be saved.");
                    var entries = new List<TablePair>();
                    foreach (var pair in value.Table.Pairs)
                    {
                        if (pair.Value.IsNil()) continue;
                        if (entries.Count >= MaximumEntries || (pair.Key.Type != DataType.String && !Index(pair.Key))) throw new InvalidDataException("Invalid table key or entry limit exceeded.");
                        entries.Add(pair);
                    }
                    writer.Write((byte)5); writer.Write(entries.Count);
                    foreach (var pair in entries.OrderBy(x => x.Key.Type == DataType.String ? 1 : 0).ThenBy(x => x.Key.Type == DataType.Number ? x.Key.Number : 0).ThenBy(x => x.Key.Type == DataType.String ? x.Key.String : "", StringComparer.Ordinal))
                    {
                        if (pair.Key.Type == DataType.String) { writer.Write((byte)0); WriteText(writer, pair.Key.String, 512); }
                        else { writer.Write((byte)1); writer.Write((int)pair.Key.Number); }
                        Write(writer, pair.Value, depth + 1, path, ref budget);
                    }
                    path.Remove(value.Table); break;
                default: throw new InvalidDataException("Only plain Lua data is supported (no functions, userdata or runtime handles).");
            }
            if (writer.BaseStream.Length > MaximumBytes) throw new InvalidDataException("Data exceeds one MiB.");
        }

        private static DynValue Read(Script script, BinaryReader reader, int depth, ref int budget)
        {
            Budget(depth, ref budget);
            switch (reader.ReadByte())
            {
                case 0: return DynValue.Nil;
                case 1: return DynValue.False;
                case 2: return DynValue.True;
                case 3:
                    var number = reader.ReadDouble();
                    if (double.IsNaN(number) || double.IsInfinity(number)) throw new InvalidDataException("Nonfinite number.");
                    return DynValue.NewNumber(number);
                case 4: return DynValue.NewString(ReadText(reader, MaximumString));
                case 5:
                    var count = reader.ReadInt32();
                    if (count < 0 || count > MaximumEntries) throw new InvalidDataException("Invalid table count.");
                    var table = new Table(script);
                    for (var i = 0; i < count; i++)
                    {
                        var tag = reader.ReadByte();
                        DynValue key;
                        if (tag == 0) key = DynValue.NewString(ReadText(reader, 512));
                        else if (tag == 1)
                        {
                            var index = reader.ReadInt32();
                            if (index < 1) throw new InvalidDataException("Invalid table index.");
                            key = DynValue.NewNumber(index);
                        }
                        else throw new InvalidDataException("Invalid table key.");
                        var value = Read(script, reader, depth + 1, ref budget);
                        if (value.IsNil() || !table.Get(key).IsNil()) throw new InvalidDataException("Nil or duplicate table entry.");
                        table.Set(key, value);
                    }
                    return DynValue.NewTable(table);
                default: throw new InvalidDataException("Unknown data tag.");
            }
        }
    }
}
