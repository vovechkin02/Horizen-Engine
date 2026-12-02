using System;
using System.Collections.Generic;
using Horizen.Entities;
using Horizen.Networking;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Persistence
{
    /// <summary>Persists opt-in local scene roots by stable game-defined keys, never transient Unity IDs.</summary>
    internal sealed class WorldCheckpointService
    {
        private readonly Script script;
        private readonly EntityService entities;
        private readonly Dictionary<string, EntityRecord> entries = new Dictionary<string, EntityRecord>(StringComparer.Ordinal);
        private bool restoring;

        internal WorldCheckpointService(Script script, EntityService entities)
        {
            this.script = script;
            this.entities = entities;
        }

        internal void Register()
        {
            var module = new Table(script);
            script.Globals.Set("WorldState", DynValue.NewTable(module));
            Bind(module, "track", 2, 2, a =>
            {
                RequireLocal();
                Prune();
                var key = PersistenceService.RecordName(a[0]);
                var record = entities.Resolve(a[1]);
                Validate(record);
                if (entries.Count >= 256 || entries.ContainsKey(key) || entries.ContainsValue(record))
                    throw new ScriptRuntimeException("Duplicate world-state registration or capacity exceeded.");
                entries.Add(key, record);
                return DynValue.True;
            });
            Bind(module, "untrack", 1, 1, a => { RequireLocal(); return DynValue.NewBoolean(entries.Remove(PersistenceService.RecordName(a[0]))); });
            Bind(module, "capture", 0, 0, a => Capture());
            Bind(module, "restore", 1, 1, a => Restore(a[0]));
            script.DoString(@"local world = WorldState
                function world.save(slot)
                    return Save.write(slot, world.capture(), 1)
                end
                function world.load(slot, backup)
                    local record = Save.read(slot, backup == true)
                    if record == nil then return false end
                    assert(record.schema == 1, 'Unsupported world checkpoint schema')
                    return world.restore(record.data)
                end", null, "Horizen/world-checkpoint");
            Horizen.Development.ApiContracts.Record(module, "save", 1, 1, false);
            Horizen.Development.ApiContracts.Record(module, "load", 1, 2, false);
        }

        private void RequireLocal()
        {
            if (restoring || NetworkAuthority.SessionActive)
                throw new ScriptRuntimeException("World checkpoints require an offline, idle world.");
        }

        private void Prune()
        {
            var stale = new List<string>();
            foreach (var pair in entries)
                if (!pair.Value.Alive) stale.Add(pair.Key);
            foreach (var key in stale) entries.Remove(key);
        }

        private static void Validate(EntityRecord record)
        {
            if (!record.Alive || record.Object.transform.parent != null)
                throw new ScriptRuntimeException("World checkpoint requires a live registered scene root.");
            NetworkAuthority.RequireLocalHierarchy(record.Object);
            if (record.Object.GetComponentInChildren<UltimateCharacterLocomotion>(true) != null ||
                record.Object.GetComponentInChildren<Rigidbody>(true) != null ||
                record.Object.GetComponentInChildren<Rigidbody2D>(true) != null)
                throw new ScriptRuntimeException("Characters and rigidbody hierarchies require explicit game-defined persistence.");
        }

        private DynValue Capture()
        {
            RequireLocal();
            Prune();
            var values = new Table(script);
            foreach (var pair in entries)
            {
                Validate(pair.Value);
                values.Set(pair.Key, new Snapshot(pair.Value).ToLua(script));
            }
            var result = new Table(script);
            result.Set("schema", DynValue.NewNumber(1));
            result.Set("entities", DynValue.NewTable(values));
            return LuaDataCodec.Copy(script, DynValue.NewTable(result));
        }

        private DynValue Restore(DynValue value)
        {
            RequireLocal();
            Prune();
            var snapshot = Table(LuaDataCodec.Copy(script, value));
            Keys(snapshot, "schema", "entities");
            Int(snapshot.Get("schema"), 1, 1);
            var rows = Table(snapshot.Get("entities"));
            var changes = new List<(Snapshot Before, Snapshot After)>();
            foreach (var pair in rows.Pairs)
            {
                var key = PersistenceService.RecordName(pair.Key);
                if (!entries.TryGetValue(key, out var record)) throw new ScriptRuntimeException("Missing world entity: " + key);
                Validate(record);
                var row = Table(pair.Value);
                Keys(row, "scene", "position", "rotation", "scale", "active");
                if (String(row.Get("scene")) != SceneKey(record.Object)) throw new ScriptRuntimeException("World entity scene mismatch: " + key);
                changes.Add((new Snapshot(record), new Snapshot(record, row)));
            }
            if (changes.Count != entries.Count) throw new ScriptRuntimeException("World checkpoint roster mismatch.");
            restoring = true;
            var applied = 0;
            try
            {
                foreach (var change in changes)
                {
                    applied++;
                    change.After.Apply();
                }
            }
            catch (Exception error)
            {
                var failures = new List<Exception> { error };
                for (var i = applied - 1; i >= 0; i--)
                    try { changes[i].Before.Apply(); }
                    catch (Exception rollback) { failures.Add(rollback); }
                if (failures.Count > 1) throw new AggregateException("World restore rollback incomplete.", failures);
                throw;
            }
            finally { restoring = false; }
            return DynValue.True;
        }

        private static string SceneKey(GameObject value)
        {
            var scene = value.scene;
            return string.IsNullOrEmpty(scene.path) ? (string.IsNullOrEmpty(scene.name) ? "<untitled>" : scene.name) : scene.path;
        }

        private sealed class Snapshot
        {
            private readonly EntityRecord record;
            private readonly Vector3 position, scale;
            private readonly Quaternion rotation;
            private readonly bool active;
            internal Snapshot(EntityRecord record)
            {
                this.record = record;
                var transform = record.Object.transform;
                position = transform.localPosition;
                rotation = transform.localRotation;
                scale = transform.localScale;
                active = record.Object.activeSelf;
            }
            internal Snapshot(EntityRecord record, Table row)
            {
                this.record = record;
                position = Vector(row.Get("position"));
                rotation = Rotation(row.Get("rotation"));
                scale = Vector(row.Get("scale"));
                active = Boolean(row.Get("active"));
            }
            internal DynValue ToLua(Script script)
            {
                var row = new Table(script);
                row.Set("scene", DynValue.NewString(SceneKey(record.Object)));
                row.Set("position", Vector(script, position));
                row.Set("rotation", Rotation(script, rotation));
                row.Set("scale", Vector(script, scale));
                row.Set("active", DynValue.NewBoolean(active));
                return DynValue.NewTable(row);
            }
            internal void Apply()
            {
                Validate(record);
                var transform = record.Object.transform;
                transform.SetLocalPositionAndRotation(position, rotation);
                transform.localScale = scale;
                record.Object.SetActive(active);
            }
        }
    }
}
