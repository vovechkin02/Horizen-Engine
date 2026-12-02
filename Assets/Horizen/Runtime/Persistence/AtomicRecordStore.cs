using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Horizen.Persistence
{
    /// <summary>Game-isolated local records with checked contents, atomic replacement and one previous generation.</summary>
    internal sealed class AtomicRecordStore
    {
        private const int MaximumRecords = 64;
        private static readonly byte[] Magic = { 72, 90, 83, 1 };
        private readonly string directory;
        private readonly object writerGate = new object();
        private int writerDepth;
        internal AtomicRecordStore(string root, string gameId, string category)
        {
            using var sha = SHA256.Create();
            var id = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(gameId))).Replace("-", "").ToLowerInvariant();
            directory = !string.IsNullOrWhiteSpace(root) && Path.IsPathRooted(root) ? Path.Combine(root, "Horizen", id, category) : null;
        }

        internal static string Name(string value)
        {
            if (value == null || !Regex.IsMatch(value, @"\A[a-z0-9][a-z0-9_-]{0,63}\z")) throw new ArgumentException("Record name must be 1–64 lowercase letters, digits, underscores or hyphens.");
            if (Regex.IsMatch(value, @"\A(?:con|prn|aux|nul|com[1-9]|lpt[1-9])\z")) throw new ArgumentException("Record name is reserved on Windows.");
            return value;
        }

        private string PathFor(string name)
        {
            RequireStorage(); return Path.Combine(directory, Name(name) + ".hzdata");
        }
        private void RequireStorage()
        {
            if (directory == null) throw new NotSupportedException("Local persistent storage is unavailable on this platform.");
        }
        internal bool Supported => directory != null;
        internal bool Exists(string name) => File.Exists(PathFor(name));
        internal bool HasBackup(string name) => File.Exists(PathFor(name) + ".bak");
        internal IEnumerable<string> Names()
        {
            RequireStorage();
            if (!Directory.Exists(directory)) return Array.Empty<string>();
            var names = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var path in Directory.EnumerateFiles(directory, "*.hzdata*", SearchOption.TopDirectoryOnly))
            {
                var file = Path.GetFileName(path);
                if (file.EndsWith(".hzdata.bak", StringComparison.Ordinal)) file = file.Substring(0, file.Length - 11);
                else if (file.EndsWith(".hzdata", StringComparison.Ordinal)) file = file.Substring(0, file.Length - 7);
                else continue;
                try { Name(file); }
                catch (ArgumentException) { continue; }
                names.Add(file);
                if (names.Count > MaximumRecords) throw new IOException("Record directory exceeds capacity.");
            }
            return names.ToArray();
        }

        internal byte[] Read(string name, bool backup = false)
        {
            var path = PathFor(name) + (backup ? ".bak" : "");
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length < 40 || stream.Length > LuaDataCodec.MaximumBytes + 40) throw new InvalidDataException("Invalid record length.");
            using var reader = new BinaryReader(stream);
            if (!reader.ReadBytes(4).SequenceEqual(Magic)) throw new InvalidDataException("Unsupported record format.");
            var size = reader.ReadInt32();
            if (size < 2 || size > LuaDataCodec.MaximumBytes || stream.Length != size + 40) throw new InvalidDataException("Invalid record size.");
            var checksum = reader.ReadBytes(32);
            var data = reader.ReadBytes(size);
            using var sha = SHA256.Create();
            if (data.Length != size || !sha.ComputeHash(data).SequenceEqual(checksum)) throw new InvalidDataException("Record checksum mismatch.");
            return data;
        }

        /// <summary>Serializes cooperative writers, including read-modify-write operations, without blocking the Unity thread on another process.</summary>
        internal T Exclusive<T>(Func<T> action)
        {
            RequireStorage();
            lock (writerGate)
            {
                if (writerDepth > 0) return action();
                Directory.CreateDirectory(directory);
                using var writerLock = new FileStream(Path.Combine(directory, ".writer.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                writerDepth++;
                try { return action(); }
                finally { writerDepth--; }
            }
        }

        internal void Write(string name, byte[] data, bool recovery = false)
        {
            Exclusive(() => { WriteCore(name, data, recovery); return true; });
        }

        private void WriteCore(string name, byte[] data, bool recovery)
        {
            var path = PathFor(name);
            if (data == null || data.Length < 2 || data.Length > LuaDataCodec.MaximumBytes) throw new ArgumentException("Invalid record payload.");
            if (!Exists(name) && !HasBackup(name) && Names().Count() >= MaximumRecords) throw new IOException("Record capacity exceeded.");
            // Never replace a corrupt primary and thereby overwrite a valid backup during an ordinary write.
            if (!recovery && Exists(name)) Read(name);
            if (!recovery && !Exists(name) && HasBackup(name)) throw new IOException("Recover or delete the orphaned backup first.");
            Directory.CreateDirectory(directory);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new BinaryWriter(stream))
                using (var sha = SHA256.Create())
                {
                    writer.Write(Magic); writer.Write(data.Length); writer.Write(sha.ComputeHash(data)); writer.Write(data);
                    writer.Flush(); stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temporary, path, recovery ? null : path + ".bak");
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        internal bool Delete(string name) => Exclusive(() => DeleteCore(name));

        private bool DeleteCore(string name)
        {
            var path = PathFor(name);
            var existed = File.Exists(path) || File.Exists(path + ".bak");
            File.Delete(path + ".bak");
            File.Delete(path);
            return existed;
        }
    }
}
