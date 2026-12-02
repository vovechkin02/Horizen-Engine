using System;
using System.IO;
using Horizen.Configuration;
using MoonSharp.Interpreter;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Persistence
{
    /// <summary>Explicit save slots, persistent namespaced data and profile record helpers.</summary>
    internal sealed class PersistenceService
    {
        private readonly Script script;
        private readonly GameManifest manifest;
        private readonly AtomicRecordStore saves;
        private readonly AtomicRecordStore storage;
        private readonly AtomicRecordStore behaviorPreferences;
        internal readonly AtomicRecordStore Profiles;
        internal readonly AtomicRecordStore ProfileBundles;
        internal readonly AtomicRecordStore WorldArchives;

        internal PersistenceService(Script script, GameManifest manifest, string root)
        {
            this.script = script;
            this.manifest = manifest;
            saves = new AtomicRecordStore(root, manifest.id, "saves");
            storage = new AtomicRecordStore(root, manifest.id, "storage");
            behaviorPreferences = new AtomicRecordStore(root, manifest.id, "behavior-preferences");
            Profiles = new AtomicRecordStore(root, manifest.id, "profiles");
            ProfileBundles = new AtomicRecordStore(root, manifest.id, "profile-bundles");
            WorldArchives = new AtomicRecordStore(root, manifest.id, "world-archives");
        }

        internal void Register()
        {
            var data = Module("Data");
            Bind(data, "copy", 1, 1, a => LuaDataCodec.Copy(script, a[0]));
            Bind(data, "encode", 1, 1, a => DynValue.NewString(Convert.ToBase64String(LuaDataCodec.Encode(a[0]))));
            Bind(data, "decode", 1, 1, a =>
            {
                var value = Text(a[0], (LuaDataCodec.MaximumBytes + 2) / 3 * 4);
                return LuaDataCodec.Decode(script, Convert.FromBase64String(value));
            });
            var save = Module("Save");
            Bind(save, "isSupported", 0, 0, a => DynValue.NewBoolean(saves.Supported));
            Bind(save, "write", 2, 3, a => Write(saves, RecordName(a[0]), a[1], a.Count == 3 ? Int(a[2], 1, int.MaxValue) : 1));
            Bind(save, "read", 1, 2, a => Read(saves, RecordName(a[0]), a.Count == 2 && Boolean(a[1])));
            Bind(save, "exists", 1, 1, a => DynValue.NewBoolean(saves.Exists(RecordName(a[0]))));
            Bind(save, "list", 0, 0, a => List(saves));
            Bind(save, "delete", 1, 1, a => DynValue.NewBoolean(saves.Delete(RecordName(a[0]))));
            Bind(save, "restoreBackup", 1, 1, a => Restore(saves, RecordName(a[0])));

            script.DoString(@"local save = Save
                function save.capture(slot, capture, schema)
                    assert(type(capture) == 'function', 'Expected capture function')
                    local value = capture()
                    if schema == nil then return save.write(slot, value) end
                    return save.write(slot, value, schema)
                end
                function save.restore(slot, restore, backup)
                    assert(type(restore) == 'function', 'Expected restore function')
                    assert(backup == nil or type(backup) == 'boolean', 'Expected backup flag')
                    local record = save.read(slot, backup == true)
                    if record == nil then return false end
                    restore(record.data, record.schema, record)
                    return true
                end", null, "Horizen/save-callbacks");
            Horizen.Development.ApiContracts.Record(save, "capture", 2, 3, false);
            Horizen.Development.ApiContracts.Record(save, "restore", 2, 3, false);

            var persistent = Module("Storage");
            Bind(persistent, "exists", 1, 1, a => DynValue.NewBoolean(storage.Exists(RecordName(a[0]))));
            Bind(persistent, "has", 2, 2, a => DynValue.NewBoolean(!ReadMap(RecordName(a[0])).Get(Key(a[1])).IsNil()));
            Bind(persistent, "get", 2, 3, a =>
            {
                var map = ReadMap(RecordName(a[0])); var value = map.Get(Key(a[1]));
                return value.IsNil() && a.Count == 3 ? LuaDataCodec.Copy(script, a[2]) : value;
            });
            Bind(persistent, "getAll", 1, 1, a => DynValue.NewTable(ReadMap(RecordName(a[0]))));
            Bind(persistent, "set", 3, 3, a => storage.Exclusive(() =>
            {
                var name = RecordName(a[0]); var map = ReadMap(name); var key = Key(a[1]);
                map.Set(key, LuaDataCodec.Copy(script, a[2]));
                Write(storage, name, DynValue.NewTable(map), 1); return DynValue.True;
            }));
            Bind(persistent, "remove", 2, 2, a => storage.Exclusive(() =>
            {
                var name = RecordName(a[0]); var map = ReadMap(name); var key = Key(a[1]);
                if (map.Get(key).IsNil()) return DynValue.False;
                map.Set(key, DynValue.Nil); Write(storage, name, DynValue.NewTable(map), 1); return DynValue.True;
            }));
            Bind(persistent, "replace", 2, 2, a =>
            {
                var name = RecordName(a[0]); var map = Table(LuaDataCodec.Copy(script, a[1]));
                ValidateMap(map); Write(storage, name, DynValue.NewTable(map), 1); return DynValue.True;
            });
            Bind(persistent, "list", 0, 0, a => List(storage));
            Bind(persistent, "clear", 1, 1, a => DynValue.NewBoolean(storage.Delete(RecordName(a[0]))));
            Bind(persistent, "restoreBackup", 1, 1, a => Restore(storage, RecordName(a[0])));
        }

        // A separate game-isolated store prevents legacy DeleteAll from removing saves or settings.
        private Table BehaviorPreferencesMap()
        {
            var record = Read(behaviorPreferences, "values", false);
            if (record.IsNil()) return new Table(script);
            if (record.Table.Get("schema").Number != 1) throw new InvalidDataException("Unsupported behavior preference schema.");
            var map = Table(record.Table.Get("data")); ValidateMap(map); return map;
        }
        internal DynValue BehaviorPreferencesGet(string key) => BehaviorPreferencesMap().Get(Key(DynValue.NewString(key)));
        internal void BehaviorPreferencesSet(string key, DynValue value)
        {
            if (value.Type != DataType.Number && value.Type != DataType.String) throw new ArgumentException("Preference values must be numbers or strings.");
            behaviorPreferences.Exclusive(() =>
            {
                var map = BehaviorPreferencesMap(); map.Set(Key(DynValue.NewString(key)), value);
                return Write(behaviorPreferences, "values", DynValue.NewTable(map), 1);
            });
        }
        internal void BehaviorPreferencesDelete(string key)
        {
            behaviorPreferences.Exclusive(() =>
            {
                var map = BehaviorPreferencesMap(); map.Set(Key(DynValue.NewString(key)), DynValue.Nil);
                return Write(behaviorPreferences, "values", DynValue.NewTable(map), 1);
            });
        }
        internal void BehaviorPreferencesClear() => behaviorPreferences.Delete("values");
        internal void BehaviorPreferencesFlush() => BehaviorPreferencesMap(); // Writes are already flushed by AtomicRecordStore.

        private Table ReadMap(string name)
        {
            var record = Read(storage, name, false);
            if (record.IsNil()) return new Table(script);
            if (record.Table.Get("schema").Number != 1) throw new InvalidDataException("Unsupported storage schema.");
            var map = Table(record.Table.Get("data")); ValidateMap(map); return map;
        }

        private static void ValidateMap(Table map)
        {
            foreach (var pair in map.Pairs) Key(pair.Key);
        }

        internal static string RecordName(DynValue value) => AtomicRecordStore.Name(String(value));
        internal static string Key(DynValue value)
        {
            var key = String(value);
            if (key.Length > 128) throw new ArgumentException("Key exceeds 128 characters.");
            return key;
        }

        internal DynValue Write(AtomicRecordStore store, string name, DynValue value, int schema)
        {
            var record = new Table(script);
            record.Set("schema", DynValue.NewNumber(schema));
            record.Set("gameVersion", DynValue.NewString(manifest.version));
            record.Set("updatedAt", DynValue.NewString(DateTime.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture)));
            if (value.IsNil()) throw new ArgumentException("Record data cannot be nil.");
            record.Set("data", value);
            var bytes = LuaDataCodec.Encode(DynValue.NewTable(record));
            var validated = DecodeRecord(bytes);
            store.Write(name, bytes);
            return Metadata(name, validated, store.HasBackup(name));
        }

        private Table DecodeRecord(byte[] bytes)
        {
            var table = Table(LuaDataCodec.Decode(script, bytes));
            Keys(table, "schema", "gameVersion", "updatedAt", "data");
            Int(table.Get("schema"), 1, int.MaxValue);
            String(table.Get("gameVersion"));
            if (!DateTime.TryParseExact(String(table.Get("updatedAt")), "O", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out _)) throw new InvalidDataException("Invalid record timestamp.");
            if (table.Get("data").IsNil()) throw new InvalidDataException("Missing record data.");
            return table;
        }

        internal DynValue Read(AtomicRecordStore store, string name, bool backup)
        {
            if (backup ? !store.HasBackup(name) : !store.Exists(name))
            {
                if (!backup && store.HasBackup(name)) throw new IOException("Primary missing; a backup is available for recovery.");
                return DynValue.Nil;
            }
            var record = DecodeRecord(store.Read(name, backup));
            record.Set("name", DynValue.NewString(name));
            record.Set("backup", DynValue.NewBoolean(backup));
            return DynValue.NewTable(record);
        }

        internal DynValue Restore(AtomicRecordStore store, string name) => store.Exclusive(() =>
        {
            var bytes = store.Read(name, true);
            var record = DecodeRecord(bytes);
            store.Write(name, bytes, true);
            return Metadata(name, record, true);
        });

        internal DynValue List(AtomicRecordStore store)
        {
            var list = new Table(script); var index = 0;
            foreach (var name in store.Names())
            {
                DynValue item;
                try { item = Metadata(name, DecodeRecord(store.Read(name)), store.HasBackup(name)); }
                catch (Exception exception) when (exception is IOException || exception is InvalidDataException || exception is ArgumentException || exception is ScriptRuntimeException || exception is UnauthorizedAccessException)
                {
                    var row = new Table(script);
                    row.Set("name", DynValue.NewString(name)); row.Set("hasBackup", DynValue.NewBoolean(store.HasBackup(name)));
                    row.Set("valid", DynValue.False); item = DynValue.NewTable(row);
                }
                list.Set(++index, item);
            }
            return DynValue.NewTable(list);
        }

        private DynValue Metadata(string name, Table record, bool backup)
        {
            var table = new Table(script);
            table.Set("name", DynValue.NewString(name)); table.Set("schema", record.Get("schema"));
            table.Set("gameVersion", record.Get("gameVersion")); table.Set("updatedAt", record.Get("updatedAt"));
            table.Set("hasBackup", DynValue.NewBoolean(backup)); table.Set("valid", DynValue.True);
            return DynValue.NewTable(table);
        }

        private Table Module(string name)
        {
            var table = new Table(script); script.Globals.Set(name, DynValue.NewTable(table)); return table;
        }
    }
}
