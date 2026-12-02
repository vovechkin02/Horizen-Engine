using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Events;
using MoonSharp.Interpreter;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;
using static Horizen.Persistence.PersistenceService;

namespace Horizen.Persistence
{
    /// <summary>Typed settings declarations and atomic local profile loading; changes are explicit, not auto-applied.</summary>
    internal sealed class SettingsService
    {
        private readonly Script script;
        private readonly PersistenceService persistence;
        private readonly LuaEventBus events;
        private Dictionary<string, Setting> definitions;
        private Table current;
        private int schema;

        internal SettingsService(Script script, PersistenceService persistence, LuaEventBus events)
        {
            this.script = script; this.persistence = persistence; this.events = events;
        }

        internal void Register()
        {
            var table = new Table(script); script.Globals.Set("Settings", DynValue.NewTable(table));
            Bind(table, "define", 1, 1, a => Define(Table(a[0])));
            Bind(table, "get", 1, 1, a => { RequireDefined(); return current.Get(RequireKey(a[0])); });
            Bind(table, "getAll", 0, 0, a => { RequireDefined(); return LuaDataCodec.Copy(script, DynValue.NewTable(current)); });
            Bind(table, "getSchema", 0, 0, a => { RequireDefined(); return DynValue.NewNumber(schema); });
            Bind(table, "set", 2, 2, a => { RequireDefined(); var key = RequireKey(a[0]); definitions[key].Validate(a[1]); current.Set(key, a[1]); Changed(key); return a[1]; });
            Bind(table, "reset", 0, 1, a =>
            {
                RequireDefined();
                if (a.Count == 1) { var key = RequireKey(a[0]); current.Set(key, definitions[key].Default); Changed(key); }
                else { current = Defaults(definitions); Changed(null); }
                return DynValue.True;
            });
            Bind(table, "save", 1, 1, a => { RequireDefined(); return persistence.Write(persistence.Profiles, RecordName(a[0]), DynValue.NewTable(current), schema); });
            Bind(table, "load", 1, 2, a =>
            {
                RequireDefined(); var record = persistence.Read(persistence.Profiles, RecordName(a[0]), a.Count == 2 && Boolean(a[1]));
                if (record.IsNil()) return DynValue.False;
                if (record.Table.Get("schema").Number != schema) throw new ScriptRuntimeException("Settings profile schema mismatch; migrate explicitly with Settings.import.");
                Import(Table(record.Table.Get("data"))); return DynValue.True;
            });
            Bind(table, "readProfile", 1, 2, a => persistence.Read(persistence.Profiles, RecordName(a[0]), a.Count == 2 && Boolean(a[1])));
            Bind(table, "import", 1, 1, a => { RequireDefined(); Import(Table(a[0])); return DynValue.True; });
            Bind(table, "list", 0, 0, a => persistence.List(persistence.Profiles));
            Bind(table, "delete", 1, 1, a => DynValue.NewBoolean(persistence.Profiles.Delete(RecordName(a[0]))));
            Bind(table, "restoreBackup", 1, 1, a => persistence.Restore(persistence.Profiles, RecordName(a[0])));
            Bind(table, "validate", 1, 1, a => { RequireDefined(); return DynValue.NewTable(ValidateValues(Table(a[0]))); });
            Bind(table, "writeBundle", 2, 2, a =>
            {
                RequireDefined();
                var bundle = new Table(script);
                bundle.Set("settings", LuaDataCodec.Copy(script, DynValue.NewTable(current)));
                bundle.Set("bindings", LuaDataCodec.Copy(script, a[1]));
                return persistence.Write(persistence.ProfileBundles, RecordName(a[0]), DynValue.NewTable(bundle), schema);
            });
            Bind(table, "readBundle", 1, 2, a =>
            {
                RequireDefined();
                var record = persistence.Read(persistence.ProfileBundles, RecordName(a[0]), a.Count == 2 && Boolean(a[1]));
                if (record.IsNil()) return DynValue.Nil;
                if (record.Table.Get("schema").Number != schema) throw new ScriptRuntimeException("Settings bundle schema mismatch.");
                var bundle = Table(record.Table.Get("data"));
                Keys(bundle, "settings", "bindings");
                bundle.Set("settings", DynValue.NewTable(ValidateValues(Table(bundle.Get("settings")))));
                return DynValue.NewTable(bundle);
            });
            Bind(table, "listBundles", 0, 0, a => persistence.List(persistence.ProfileBundles));
            Bind(table, "deleteBundle", 1, 1, a => DynValue.NewBoolean(persistence.ProfileBundles.Delete(RecordName(a[0]))));
            Bind(table, "restoreBundleBackup", 1, 1, a => persistence.Restore(persistence.ProfileBundles, RecordName(a[0])));
            Bind(table, "__requireApplyPermission", 0, 0, a => { Horizen.Lifetimes.ExecutionPolicy.RequireGlobalMutation("Settings.loadBundle"); return DynValue.Nil; });
            script.DoString(@"local settings = Settings
                local requireApplyPermission = settings.__requireApplyPermission
                settings.__requireApplyPermission = nil
                function settings.saveBundle(name, input)
                    return settings.writeBundle(name, input:exportProfileData())
                end
                function settings.loadBundle(name, input, backup)
                    requireApplyPermission()
                    local bundle = settings.readBundle(name, backup == true)
                    if bundle == nil then return false end
                    input:importProfileData(bundle.bindings)
                    settings.import(bundle.settings)
                    return true
                end
                function settings.applyPresentation()
                    local s = settings.getAll()
                    local undo = {}
                    local function change(restore, apply)
                        undo[#undo+1] = restore
                        apply()
                    end
                    local ok, problem = pcall(function()
                        if s.masterVolume ~= nil then
                            local old = Audio.getMasterVolume()
                            change(function() Audio.setMasterVolume(old) end, function() Audio.setMasterVolume(s.masterVolume) end)
                        end
                        if s.targetFrameRate ~= nil then
                            local old = Application.getTargetFrameRate()
                            change(function() Application.setTargetFrameRate(old) end, function() Application.setTargetFrameRate(s.targetFrameRate) end)
                        end
                        local quality = {vSync=s.vSync,antiAliasing=s.antiAliasing,shadowDistance=s.shadowDistance,lodBias=s.lodBias}
                        if s.qualityLevel ~= nil then
                            local old = Graphics.getQuality()
                            change(function() Graphics.setQuality(old) end, function() Graphics.setQuality({level=s.qualityLevel}) end)
                        end
                        if next(quality) ~= nil then
                            local old = Graphics.getQuality()
                            change(function() Graphics.setQuality(old) end, function() Graphics.setQuality(quality) end)
                        end
                        if s.locale ~= nil then
                            local old = Localization.getLocale()
                            change(function() Localization.setLocale(old) end, function() Localization.setLocale(s.locale) end)
                        end
                        -- Resolution requests are asynchronous; issue them last, after synchronous changes succeed.
                        if s.screenWidth ~= nil or s.screenHeight ~= nil or s.displayMode ~= nil then
                            assert(s.screenWidth ~= nil and s.screenHeight ~= nil, 'Both screen dimensions are required')
                            if s.displayMode ~= nil then Screen.setResolution(s.screenWidth,s.screenHeight,s.displayMode)
                            else Screen.setResolution(s.screenWidth,s.screenHeight) end
                        end
                    end)
                    if not ok then
                        local failed = false
                        for i=#undo,1,-1 do if not pcall(undo[i]) then failed = true end end
                        if failed then error('Settings apply failed; rollback incomplete: '..tostring(problem),2) end
                        error(problem,2)
                    end
                    return true
                end", null, "Horizen/settings-presentation");
            Horizen.Development.ApiContracts.Record(table, "saveBundle", 2, 2, false);
            Horizen.Development.ApiContracts.Record(table, "loadBundle", 2, 3, false);
            Horizen.Development.ApiContracts.Record(table, "applyPresentation", 0, 0, false);
        }

        private DynValue Define(Table options)
        {
            if (definitions != null) throw new ScriptRuntimeException("Settings are already defined for this VM.");
            Keys(options, "schema", "values");
            var version = Int(options.Get("schema"), 1, int.MaxValue);
            var entries = Table(options.Get("values"));
            if (entries.MetaTable != null) throw new ScriptRuntimeException("Expected plain settings declarations.");
            var next = new Dictionary<string, Setting>(StringComparer.Ordinal);
            foreach (var pair in entries.Pairs)
            {
                if (next.Count >= 128) throw new ScriptRuntimeException("Too many settings.");
                var key = Key(pair.Key); var definition = Table(pair.Value);
                Keys(definition, "type", "default", "min", "max", "choices");
                next.Add(key, new Setting(definition));
            }
            if (next.Count == 0) throw new ScriptRuntimeException("Settings schema must contain at least one setting.");
            var values = Defaults(next); definitions = next; current = values; schema = version;
            return DynValue.True;
        }

        private Table Defaults(Dictionary<string, Setting> settings)
        {
            var table = new Table(script);
            foreach (var pair in settings) table.Set(pair.Key, pair.Value.Default);
            return table;
        }

        private Table ValidateValues(Table values)
        {
            if (values.MetaTable != null) throw new ScriptRuntimeException("Expected plain settings values.");
            var next = Defaults(definitions);
            foreach (var pair in values.Pairs)
            {
                var key = RequireKey(pair.Key); definitions[key].Validate(pair.Value); next.Set(key, pair.Value);
            }
            return next;
        }

        private void Import(Table values)
        {
            current = ValidateValues(values);
            Changed(null);
        }

        private void RequireDefined() { if (definitions == null) throw new ScriptRuntimeException("Define settings first."); }
        private string RequireKey(DynValue value)
        {
            var key = Key(value);
            if (!definitions.ContainsKey(key)) throw new ScriptRuntimeException("Unknown setting: " + key);
            return key;
        }

        private void Changed(string key)
        {
            var payload = new Table(script);
            if (key != null) { payload.Set("key", DynValue.NewString(key)); payload.Set("value", current.Get(key)); }
            payload.Set("values", LuaDataCodec.Copy(script, DynValue.NewTable(current)));
            events.Emit("global:settings.changed", DynValue.NewTable(payload));
        }

        private sealed class Setting
        {
            internal readonly DynValue Default;
            private readonly string type;
            private readonly double? min, max;
            private readonly HashSet<string> choices;
            internal Setting(Table definition)
            {
                type = String(definition.Get("type"));
                if (type != "boolean" && type != "number" && type != "integer" && type != "string") throw new ScriptRuntimeException("Unsupported setting type.");
                var numeric = type == "number" || type == "integer";
                if (!definition.Get("min").IsNil()) { if (!numeric) throw new ScriptRuntimeException("Only numeric settings can have bounds."); min = Numeric(definition.Get("min")); }
                if (!definition.Get("max").IsNil()) { if (!numeric) throw new ScriptRuntimeException("Only numeric settings can have bounds."); max = Numeric(definition.Get("max")); }
                if (min.HasValue && max.HasValue && min > max) throw new ScriptRuntimeException("Setting bounds are reversed.");
                if (!definition.Get("choices").IsNil())
                {
                    if (type != "string") throw new ScriptRuntimeException("Choices require a string setting.");
                    var entries = Table(definition.Get("choices"));
                    if (entries.MetaTable != null || entries.Length < 1 || entries.Length > 128 || entries.Pairs.Count() != entries.Length) throw new ScriptRuntimeException("Expected contiguous choices.");
                    choices = new HashSet<string>(StringComparer.Ordinal);
                    for (var i = 1; i <= entries.Length; i++) if (!choices.Add(Text(entries.Get(i), 512))) throw new ScriptRuntimeException("Duplicate choice.");
                }
                Default = definition.Get("default"); Validate(Default);
            }
            private static double Numeric(DynValue value)
            {
                if (value.Type != DataType.Number || double.IsNaN(value.Number) || double.IsInfinity(value.Number) || Math.Abs(value.Number) > 9007199254740991d) throw new ScriptRuntimeException("Expected finite setting number.");
                return value.Number;
            }
            internal void Validate(DynValue value)
            {
                if (type == "boolean") { Boolean(value); return; }
                if (type == "string")
                {
                    var text = Text(value, 512); if (choices != null && !choices.Contains(text)) throw new ScriptRuntimeException("Setting choice is invalid."); return;
                }
                var number = Numeric(value);
                if (type == "integer" && Math.Truncate(number) != number || min.HasValue && number < min.Value || max.HasValue && number > max.Value) throw new ScriptRuntimeException("Setting is outside its declared range.");
            }
        }
    }
}
