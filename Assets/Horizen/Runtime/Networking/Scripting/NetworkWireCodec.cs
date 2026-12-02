using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using MoonSharp.Interpreter;

namespace Horizen.Networking.Scripting
{
    /// <summary>Versioned, bounded plain-data wire format. Never deserializes CLR objects or Lua code.</summary>
    public static class NetworkWireCodec
    {
        public const int MaxPacket = 8192;
        private const int MaxString = 2048;
        private const int MaxEntries = 128;
        private const int MaxDepth = 8;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal enum Kind : byte { Hello = 1, Ready, Request, Result, Failure, Message, Variable, RemoveVariable, ControlGrant, ControlInput, VariableSyncRequest, VariableSyncBegin, VariableSyncEntry, VariableSyncEnd, ControlCommand, ControlResult, ControlState, ControlPose }

        internal sealed class Packet
        {
            internal Kind Type;
            internal ulong Id;
            internal string Name;
            internal DynValue Value;
        }

        internal static byte[] Encode(Kind kind, ulong id, string name, DynValue value)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Utf8, true);
            writer.Write((byte)1);
            writer.Write((byte)kind);
            writer.Write(id);
            WriteString(writer, name ?? "");
            var remaining = 512;
            Write(writer, value ?? DynValue.Nil, 0, new HashSet<Table>(), ref remaining);
            writer.Flush();
            if (stream.Length > MaxPacket) throw new ArgumentException("Network packet exceeds 8192 bytes.");
            return stream.ToArray();
        }

        internal static Packet Decode(Script script, byte[] bytes)
        {
            if (bytes == null || bytes.Length > MaxPacket || bytes.Length < 13) throw new InvalidDataException("Invalid packet size.");
            using var stream = new MemoryStream(bytes, false);
            using var reader = new BinaryReader(stream, Utf8, true);
            if (reader.ReadByte() != 1) throw new InvalidDataException("Unsupported protocol version.");
            var type = (Kind)reader.ReadByte();
            if (!Enum.IsDefined(typeof(Kind), type)) throw new InvalidDataException("Unknown packet type.");
            var packet = new Packet { Type = type, Id = reader.ReadUInt64(), Name = ReadString(reader) };
            var remaining = 512;
            packet.Value = Read(script, reader, 0, ref remaining);
            if (stream.Position != stream.Length) throw new InvalidDataException("Trailing packet data.");
            return packet;
        }

        /// <summary>Validates and deep-copies a plain data value using the same transport limits.</summary>
        public static DynValue Copy(Script script, DynValue value) => Decode(script, Encode(Kind.Message, 0, "", value)).Value;

        private static void WriteString(BinaryWriter writer, string value)
        {
            var bytes = Utf8.GetBytes(value);
            if (bytes.Length > MaxString) throw new ArgumentException("Network string exceeds 2048 UTF-8 bytes.");
            writer.Write((ushort)bytes.Length);
            writer.Write(bytes);
        }

        private static string ReadString(BinaryReader reader)
        {
            var length = reader.ReadUInt16();
            if (length > MaxString) throw new InvalidDataException("Network string is too long.");
            var bytes = reader.ReadBytes(length);
            if (bytes.Length != length) throw new EndOfStreamException();
            return Utf8.GetString(bytes);
        }

        private static void Budget(int depth, ref int remaining)
        {
            if (depth > MaxDepth || --remaining < 0) throw new InvalidDataException("Network value exceeds structural limits.");
        }

        private static void Write(BinaryWriter writer, DynValue value, int depth, HashSet<Table> path, ref int remaining)
        {
            Budget(depth, ref remaining);
            switch (value.Type)
            {
                case DataType.Nil: case DataType.Void: writer.Write((byte)0); break;
                case DataType.Boolean: writer.Write(value.Boolean ? (byte)2 : (byte)1); break;
                case DataType.Number:
                    if (double.IsNaN(value.Number) || double.IsInfinity(value.Number)) throw new ArgumentException("Nonfinite network number.");
                    writer.Write((byte)3); writer.Write(value.Number); break;
                case DataType.String: writer.Write((byte)4); WriteString(writer, value.String); break;
                case DataType.Table:
                    if (!path.Add(value.Table)) throw new ArgumentException("Cyclic network table.");
                    if (value.Table.MetaTable != null) throw new ArgumentException("Network tables must not have metatables.");
                    var entries = new List<TablePair>();
                    foreach (var pair in value.Table.Pairs)
                    {
                        if (entries.Count >= MaxEntries) throw new ArgumentException("Too many network table entries.");
                        entries.Add(pair);
                    }
                    writer.Write((byte)5); writer.Write((ushort)entries.Count);
                    foreach (var pair in entries)
                    {
                        if (pair.Key.Type == DataType.String) { writer.Write((byte)0); WriteString(writer, pair.Key.String); }
                        else if (pair.Key.Type == DataType.Number && pair.Key.Number >= 1 && pair.Key.Number <= 65535 && Math.Truncate(pair.Key.Number) == pair.Key.Number)
                        { writer.Write((byte)1); writer.Write((ushort)pair.Key.Number); }
                        else throw new ArgumentException("Network table keys must be strings or positive integer indices.");
                        Write(writer, pair.Value, depth + 1, path, ref remaining);
                        if (writer.BaseStream.Length > MaxPacket) throw new ArgumentException("Network packet too large.");
                    }
                    path.Remove(value.Table); break;
                default: throw new ArgumentException("Only plain Lua data can cross the network.");
            }
        }

        private static DynValue Read(Script script, BinaryReader reader, int depth, ref int remaining)
        {
            Budget(depth, ref remaining);
            switch (reader.ReadByte())
            {
                case 0: return DynValue.Nil;
                case 1: return DynValue.False;
                case 2: return DynValue.True;
                case 3:
                    var number = reader.ReadDouble();
                    if (double.IsNaN(number) || double.IsInfinity(number)) throw new InvalidDataException("Nonfinite network number.");
                    return DynValue.NewNumber(number);
                case 4: return DynValue.NewString(ReadString(reader));
                case 5:
                    var count = reader.ReadUInt16();
                    if (count > MaxEntries) throw new InvalidDataException("Too many table entries.");
                    var table = new Table(script);
                    for (var i = 0; i < count; i++)
                    {
                        var keyType = reader.ReadByte();
                        DynValue key;
                        if (keyType == 0) key = DynValue.NewString(ReadString(reader));
                        else if (keyType == 1)
                        {
                            var index = reader.ReadUInt16();
                            if (index == 0) throw new InvalidDataException("Invalid table index.");
                            key = DynValue.NewNumber(index);
                        }
                        else throw new InvalidDataException("Invalid table key.");
                        var value = Read(script, reader, depth + 1, ref remaining);
                        if (value.IsNil() || !table.Get(key).IsNil()) throw new InvalidDataException("Nil or duplicate table entry.");
                        table.Set(key, value);
                    }
                    return DynValue.NewTable(table);
                default: throw new InvalidDataException("Unknown network value type.");
            }
        }
    }
}
