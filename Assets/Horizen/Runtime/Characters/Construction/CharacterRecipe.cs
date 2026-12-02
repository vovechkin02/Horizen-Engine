using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Characters.Control;
using Horizen.Persistence;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character.Abilities;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters.Construction
{
    /// <summary>Versioned portable reconstruction contract. References authored assets by address, never Unity instance IDs.</summary>
    internal sealed class CharacterRecipe
    {
        internal CharacterDefinition Definition;
        internal string Prefab;
        internal CharacterService.SpawnOptions Spawn;
        internal Table Data;
        internal Table Configuration;
        internal readonly List<LuaCapabilityDefinition> Custom = new List<LuaCapabilityDefinition>();
        internal readonly List<(string Group, int Index, string Kind, string Name, DynValue Properties, LuaCapabilityDefinition Custom)> Install = new List<(string, int, string, string, DynValue, LuaCapabilityDefinition)>();
        internal string ActiveMovement;
        internal bool RequiresConfiguration => Configuration != null || Install.Count != 0 || ActiveMovement != null;

        internal static DynValue Make(Script script, CharacterDefinition definition)
        {
            definition.Validate();
            var result = New(script);
            var json = JsonUtility.ToJson(definition);
            if (System.Text.Encoding.UTF8.GetByteCount(json) > 65536) throw new ArgumentException("Construction recipe exceeds portable string limit.");
            result.Set("definition", DynValue.NewString(json));
            return DynValue.NewTable(result);
        }

        internal static DynValue MakePrefab(Script script, string address)
        {
            var result = New(script);
            result.Set("prefab", DynValue.NewString(address));
            return DynValue.NewTable(result);
        }

        private static Table New(Script script)
        {
            var result = new Table(script);
            result.Set("schema", DynValue.NewNumber(1));
            return result;
        }

        internal static CharacterRecipe Parse(Script script, DynValue value)
        {
            var data = Table(LuaDataCodec.Copy(script, value));
            CharacterReconfiguration.Keys(data, "schema", "definition", "prefab", "spawn", "configuration", "nativeAbilities", "nativeEffects", "nativeMovementTypes", "customAbilities", "customEffects", "customMovementTypes", "activeMovement", "installOrder");
            if (data.Get("schema").Type != DataType.Number || data.Get("schema").Number != 1 || data.Get("definition").IsNil() == data.Get("prefab").IsNil()) throw new ArgumentException("Recipe requires schema 1 and exactly one construction source.");
            var recipe = new CharacterRecipe { Data = data };
            if (!data.Get("definition").IsNil())
            {
                var json = data.Get("definition");
                if (json.Type != DataType.String || System.Text.Encoding.UTF8.GetByteCount(json.String) > 65536) throw new ArgumentException("Invalid portable definition JSON.");
                recipe.Definition = JsonUtility.FromJson<CharacterDefinition>(json.String) ?? throw new ArgumentException("Invalid character definition.");
                recipe.Definition.Validate();
                CharacterAssembler.ValidatePerspective(recipe.Definition);
            }
            else recipe.Prefab = String(data.Get("prefab"));
            var spawn = data.Get("spawn");
            if (!spawn.IsNil()) CharacterReconfiguration.Keys(Table(spawn), "id", "name", "position", "rotation", "active");
            recipe.Spawn = CharacterBindings.ParseSpawn(spawn);
            if (recipe.Definition != null)
            {
                var definition = recipe.Definition;
                definition.id = recipe.Spawn.Id ?? definition.id;
                definition.name = recipe.Spawn.Name ?? definition.name;
                definition.position = recipe.Spawn.Position ?? definition.position;
                definition.rotation = recipe.Spawn.Rotation ?? definition.rotation;
                definition.active = recipe.Spawn.Active ?? definition.active;
                definition.Validate();
            }
            if (!data.Get("configuration").IsNil())
            {
                recipe.Configuration = Table(data.Get("configuration"));
                CharacterReconfiguration.Keys(recipe.Configuration, "locomotion", "abilities", "effects", "movementTypes");
            }
            void NativeGroup(string field, string kind)
            {
                var index = 0;
                foreach (var row in Rows(data.Get(field), 32))
                {
                    CharacterReconfiguration.Keys(row, "type", "properties");
                    var name = String(row.Get("type"));
                    var type = CharacterTypeRegistry.Resolve(kind, name);
                    if (kind == "ability" && !CharacterTypeRegistry.CanAdd(type)) throw new ArgumentException("Ability requires authored dependencies: " + name);
                    if (kind == "effect" && type == typeof(RuntimeAudioClipEffect)) throw new ArgumentException("Use an authored effect or explicit addAudio for Addressable audio clips.");
                    var properties = row.Get("properties");
                    if (kind == "movementType" && !properties.IsNil()) throw new ArgumentException("Configure native movement properties in configuration.movementTypes.");
                    CharacterProperties.Prepare(type, properties);
                    recipe.Install.Add((field, ++index, kind, name, properties, null));
                }
            }
            NativeGroup("nativeAbilities", "ability"); NativeGroup("nativeEffects", "effect"); NativeGroup("nativeMovementTypes", "movementType");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void CustomGroup(string field, string kind, int limit)
            {
                var index = 0;
                foreach (var row in Rows(data.Get(field), limit))
                {
                    var definition = LuaCapabilityDefinition.Parse(kind, row);
                    if (!names.Add(definition.Name)) throw new ArgumentException("Duplicate custom capability name.");
                    recipe.Custom.Add(definition);
                    recipe.Install.Add((field, ++index, kind, definition.Name, DynValue.Nil, definition));
                }
            }
            CustomGroup("customAbilities", "ability", 32); CustomGroup("customEffects", "effect", 32); CustomGroup("customMovementTypes", "movement", 2);
            if (recipe.Custom.Where(item => item.Kind == "movement").GroupBy(item => item.FirstPerson).Any(group => group.Count() > 1)) throw new ArgumentException("Only one custom movement type per perspective is supported.");
            if (!data.Get("installOrder").IsNil())
            {
                var pending = recipe.Install.ToDictionary(item => (item.Group, item.Index));
                var ordered = new List<(string Group, int Index, string Kind, string Name, DynValue Properties, LuaCapabilityDefinition Custom)>();
                foreach (var row in Rows(data.Get("installOrder"), 162))
                {
                    CharacterReconfiguration.Keys(row, "group", "index");
                    var group = String(row.Get("group")); var index = Number(row.Get("index"));
                    if (index < 1 || index > 32 || Math.Truncate(index) != index || !pending.TryGetValue((group, (int)index), out var item)) throw new ArgumentException("Invalid or duplicate recipe install-order entry.");
                    pending.Remove((group, (int)index)); ordered.Add(item);
                }
                if (pending.Count != 0) throw new ArgumentException("Install order must include every addition exactly once.");
                recipe.Install.Clear(); recipe.Install.AddRange(ordered);
            }
            if (!data.Get("activeMovement").IsNil()) recipe.ActiveMovement = String(data.Get("activeMovement"));
            return recipe;
        }

        internal static IEnumerable<Table> Rows(DynValue value, int limit)
        {
            if (value.IsNil()) yield break;
            var rows = Table(value);
            if (rows.MetaTable != null || rows.Length > limit || rows.Pairs.Count() != rows.Length) throw new ArgumentException("Expected a bounded dense list.");
            for (var i = 1; i <= rows.Length; i++) yield return Table(rows.Get(i));
        }

        /// <summary>Captures explicitly selected round-trippable native properties; excludes lifecycle setters.</summary>
        internal static DynValue Capture(Script script, CharacterService.Record record, Table selection)
        {
            record.Control.Check();
            CharacterReconfiguration.Keys(selection, "locomotion", "abilities", "effects", "movementTypes");
            var result = new Table(script);
            var count = 0;
            DynValue Properties(object native, DynValue requested)
            {
                if (native is ScriptMovementAbility || CharacterControl.CustomDefinition(native) != null) throw new ArgumentException("Custom capabilities have separate portable definitions.");
                var keys = Table(requested);
                if (keys.MetaTable != null || keys.Length > 128 || keys.Pairs.Count() != keys.Length) throw new ArgumentException("Expected a property-name array.");
                var properties = new Table(script);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var i = 1; i <= keys.Length; i++)
                {
                    var key = String(keys.Get(i));
                    if (++count > 256 || !seen.Add(key) || !CharacterReconfiguration.IsPortableProperty(key)) throw new ArgumentException("Duplicate, excessive or lifecycle-only property: " + key);
                    var current = CharacterProperties.Get(script, native, key);
                    if (current.IsNil()) throw new ArgumentException("Property has no portable value: " + key);
                    properties.Set(key, current);
                }
                CharacterProperties.Prepare(native.GetType(), DynValue.NewTable(properties));
                return DynValue.NewTable(properties);
            }
            if (!selection.Get("locomotion").IsNil()) result.Set("locomotion", Properties(record.Locomotion, selection.Get("locomotion")));
            void Group(string name, Func<string, int, object> find)
            {
                if (selection.Get(name).IsNil()) return;
                var list = new Table(script); var index = 0;
                foreach (var row in Rows(selection.Get(name), 128))
                {
                    CharacterReconfiguration.Keys(row, "type", "occurrence", "properties");
                    var type = String(row.Get("type"));
                    var occurrence = row.Get("occurrence").IsNil() ? 1 : Number(row.Get("occurrence"));
                    if (occurrence < 1 || occurrence > 128 || Math.Truncate(occurrence) != occurrence) throw new ArgumentException("Invalid native occurrence.");
                    var native = find(type, (int)occurrence) ?? throw new ArgumentException("Native target not installed: " + type);
                    var entry = new Table(script); entry.Set("type", DynValue.NewString(type)); entry.Set("occurrence", DynValue.NewNumber(occurrence)); entry.Set("properties", Properties(native, row.Get("properties")));
                    list.Set(++index, DynValue.NewTable(entry));
                }
                result.Set(name, DynValue.NewTable(list));
            }
            Group("abilities", (name, occurrence) => record.Control.FindAbility(name, occurrence));
            Group("effects", (name, occurrence) => record.Control.FindEffect(name, occurrence));
            Group("movementTypes", (name, occurrence) => occurrence == 1 ? record.Control.FindMovement(name) : null);
            return LuaDataCodec.Copy(script, DynValue.NewTable(result));
        }

        /// <summary>Inspects current allowlisted native values, with explicit omissions. No arbitrary reflection or setters are invoked.</summary>
        internal static DynValue InspectValues(Script script, CharacterService.Record record)
        {
            record.Control.Check();
            var configuration = new Table(script); var omissions = new Table(script); var omitted = 0; var captured = 0;
            DynValue CaptureValues(string group, object native, string type, int occurrence)
            {
                var row = new Table(script);
                foreach (var descriptor in CharacterProperties.List(script, native.GetType()).Table.Pairs)
                {
                    var key = String(descriptor.Value.Table.Get("name"));
                    string reason = null;
                    if (!CharacterReconfiguration.IsPortableProperty(key)) reason = "Lifecycle-only property";
                    else if (captured >= 256) reason = "Configuration capacity reached";
                    else
                    {
                        try
                        {
                            var value = CharacterProperties.Get(script, native, key);
                            if (value.IsNil()) throw new InvalidOperationException("Native value is null.");
                            var test = new Table(script); test.Set(key, value);
                            CharacterProperties.Prepare(native.GetType(), DynValue.NewTable(test));
                            row.Set(key, value); captured++;
                        }
                        catch (Exception error) { reason = error.Message; }
                    }
                    if (reason == null) continue;
                    omitted++;
                    if (omissions.Length >= 256) continue;
                    var omission = new Table(script);
                    omission.Set("group", DynValue.NewString(group)); omission.Set("type", DynValue.NewString(type)); omission.Set("occurrence", DynValue.NewNumber(occurrence)); omission.Set("property", DynValue.NewString(key));
                    omission.Set("reason", DynValue.NewString(reason.Length > 512 ? reason.Substring(0, 512) : reason));
                    omissions.Set(omissions.Length + 1, DynValue.NewTable(omission));
                }
                return DynValue.NewTable(row);
            }
            configuration.Set("locomotion", CaptureValues("locomotion", record.Locomotion, record.Locomotion.GetType().Name, 1));
            void Group(string name, IEnumerable<object> values)
            {
                var rows = new Table(script); var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var native in values)
                {
                    if (native is ScriptMovementAbility || CharacterControl.CustomDefinition(native) != null) continue;
                    var type = CharacterTypeRegistry.Name(native); counts.TryGetValue(type, out var occurrence); counts[type] = ++occurrence;
                    var properties = CaptureValues(name, native, type, occurrence);
                    if (!properties.Table.Pairs.Any()) continue;
                    var row = new Table(script); row.Set("type", DynValue.NewString(type)); row.Set("occurrence", DynValue.NewNumber(occurrence)); row.Set("properties", properties);
                    rows.Set(rows.Length + 1, DynValue.NewTable(row));
                }
                configuration.Set(name, DynValue.NewTable(rows));
            }
            Group("abilities", record.Control.Abilities()); Group("effects", record.Control.Effects()); Group("movementTypes", record.Control.MovementTypes());
            var result = new Table(script); result.Set("configuration", DynValue.NewTable(configuration)); result.Set("omissions", DynValue.NewTable(omissions)); result.Set("captured", DynValue.NewNumber(captured)); result.Set("omitted", DynValue.NewNumber(omitted));
            return LuaDataCodec.Copy(script, DynValue.NewTable(result));
        }

        /// <summary>Reports installed native structure and portable property descriptors, not inferred asset addresses.</summary>
        internal static DynValue Inspect(Script script, CharacterService.Record record)
        {
            record.Control.Check();
            var result = new Table(script);
            result.Set("controller", DynValue.NewString(record.Controller));
            result.Set("source", DynValue.NewString(record.Definition != null ? "definition" : record.PrefabAddress != null ? "prefab" : "attached"));
            result.Set("canExportRecipe", DynValue.NewBoolean(record.Definition != null || record.PrefabAddress != null));
            result.Set("hasNonportableAudioEffects", DynValue.NewBoolean(record.Control.Effects().Any(item => item is RuntimeAudioClipEffect && !record.Control.IsRecipeAddition(item))));
            result.Set("hasNonportableAudio", DynValue.NewBoolean(record.Control.HasUnportableAudio));
            result.Set("hasNonportablePresentation", DynValue.NewBoolean(record.Presentation.HasUnportablePresentation));
            result.Set("locomotion", CharacterProperties.List(script, record.Locomotion.GetType()));
            DynValue Describe(IEnumerable<object> native)
            {
                var list = new Table(script); var index = 0;
                var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in native.Take(128))
                {
                    if (item is ScriptMovementAbility) continue;
                    var name = CharacterTypeRegistry.Name(item);
                    counts.TryGetValue(name, out var occurrence); counts[name] = ++occurrence;
                    var row = new Table(script);
                    row.Set("type", DynValue.NewString(name)); row.Set("occurrence", DynValue.NewNumber(occurrence));
                    row.Set("properties", CharacterProperties.List(script, item.GetType()));
                    var custom = CharacterControl.CustomDefinition(item);
                    if (custom != null) row.Set("custom", custom.ToLua(script));
                    list.Set(++index, DynValue.NewTable(row));
                }
                return DynValue.NewTable(list);
            }
            result.Set("abilities", Describe(record.Control.Abilities())); result.Set("effects", Describe(record.Control.Effects())); result.Set("movementTypes", Describe(record.Control.MovementTypes()));
            result.Set("activeMovement", record.Locomotion.ActiveMovementType == null ? DynValue.Nil : DynValue.NewString(CharacterTypeRegistry.Name(record.Locomotion.ActiveMovementType)));
            var components = new Table(script); var componentIndex = 0;
            foreach (var component in record.Entity.Object.GetComponents<Component>().Where(component => component != null).Take(128)) components.Set(++componentIndex, DynValue.NewString(component.GetType().FullName));
            result.Set("rootComponents", DynValue.NewTable(components));
            return DynValue.NewTable(result);
        }
    }
}
