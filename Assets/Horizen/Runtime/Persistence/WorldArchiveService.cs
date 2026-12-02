using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Assets;
using Horizen.Characters;
using Horizen.Characters.Construction;
using Horizen.Entities;
using Horizen.Gameplay.Behaviors;
using Horizen.Gameplay.Behaviors.Tasks;
using Horizen.Lifetimes;
using Horizen.Networking;
using Horizen.Scenes;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Traits;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;
using NativeAttribute = Opsive.UltimateCharacterController.Traits.Attribute;

namespace Horizen.Persistence
{
    /// <summary>Reconstructs an explicit stable-ID roster into a new disposable candidate world.</summary>
    internal sealed class WorldArchiveService
    {
        private readonly Script script;
        private readonly EntityService entities;
        private readonly CharacterService characters;
        private readonly BehaviorService behaviors;
        private readonly SceneService scenes;
        private readonly AssetService assets;
        private readonly LuaScheduler scheduler;
        private readonly PersistenceService persistence;
        private readonly Func<CallbackArguments, int, ResourceScope> scope;
        private readonly Dictionary<string, Table> components = new Dictionary<string, Table>(StringComparer.Ordinal);
        private bool restoring;

        internal WorldArchiveService(Script script, EntityService entities, CharacterService characters, BehaviorService behaviors,
            SceneService scenes, AssetService assets, LuaScheduler scheduler, PersistenceService persistence, Func<CallbackArguments, int, ResourceScope> scope)
        {
            this.script = script; this.entities = entities; this.characters = characters; this.behaviors = behaviors;
            this.scenes = scenes; this.assets = assets; this.scheduler = scheduler; this.persistence = persistence; this.scope = scope;
        }

        internal void Register()
        {
            var module = new Table(script);
            script.Globals.Set("WorldArchive", DynValue.NewTable(module));
            Bind(module, "registerComponent", 2, 2, a =>
            {
                RequireIdle(); var name = ComponentName(a[0]); var definition = Table(a[1]);
                if (components.Count >= 128 || definition.MetaTable != null || !components.TryAdd(name, definition)) throw new ArgumentException("Duplicate or invalid archive component definition.");
                return DynValue.True;
            });
            Bind(module, "capture", 1, 1, a => Capture(a[0]));
            Bind(module, "validate", 1, 1, a => { Parse(a[0]); return DynValue.True; });
            Bind(module, "restore", 1, 2, a => Restore(a[0], scope(a, 1)));
            Bind(module, "save", 2, 2, a => persistence.Write(persistence.WorldArchives, PersistenceService.RecordName(a[0]), Capture(a[1]), 1));
            Bind(module, "read", 1, 2, a => persistence.Read(persistence.WorldArchives, PersistenceService.RecordName(a[0]), a.Count == 2 && Boolean(a[1])));
            Bind(module, "load", 1, 3, a =>
            {
                RequireIdle();
                var record = persistence.Read(persistence.WorldArchives, PersistenceService.RecordName(a[0]), a.Count == 3 && Boolean(a[2]));
                if (record.IsNil()) return DynValue.Nil;
                Int(record.Table.Get("schema"), 1, 1);
                return Restore(record.Table.Get("data"), scope(a, 1));
            });
            Bind(module, "list", 0, 0, a => persistence.List(persistence.WorldArchives));
            Bind(module, "delete", 1, 1, a => DynValue.NewBoolean(persistence.WorldArchives.Delete(PersistenceService.RecordName(a[0]))));
            Bind(module, "restoreBackup", 1, 1, a => persistence.Restore(persistence.WorldArchives, PersistenceService.RecordName(a[0])));
        }

        private void RequireIdle()
        {
            if (restoring || NetworkAuthority.SessionActive || scenes.HasPendingOperations)
                throw new InvalidOperationException("World archive requires an idle offline scene.");
        }

        private static string SceneKey(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) throw new InvalidOperationException("Scene is not loaded.");
            return string.IsNullOrEmpty(scene.path) ? (string.IsNullOrEmpty(scene.name) ? "<untitled>" : scene.name) : scene.path;
        }

        internal static void Dense(Table table, int max)
        {
            if (table.MetaTable != null || table.Length > max || table.Pairs.Count() != table.Length) throw new ArgumentException("Invalid dense archive list.");
            for (var i = 1; i <= table.Length; i++) if (table.Get(i).IsNil()) throw new ArgumentException("Missing archive list entry.");
        }

        private DynValue Capture(DynValue input)
        {
            RequireIdle();
            var options = Table(input); Keys(options, "entities", "data", "multiScene", "liveState");
            var multi = !options.Get("multiScene").IsNil() && Boolean(options.Get("multiScene"));
            var extended = multi || !options.Get("liveState").IsNil() && Boolean(options.Get("liveState"));
            var refs = Table(options.Get("entities"));
            if (refs.MetaTable != null || refs.Pairs.Count() > 128) throw new ArgumentException("World archive supports up to 128 entities.");
            var current = SceneManager.GetActiveScene();
            var manifest = new Table(script);
            var activeKey = AddScene(current);
            string AddScene(Scene scene)
            {
                var address = scenes.ArchiveAddress(scene);
                var key = address == null ? "scene:" + SceneKey(scene) : "address:" + address;
                if (manifest.Get(key).IsNil())
                {
                    if (manifest.Pairs.Count() >= 8) throw new InvalidOperationException("World archive supports at most eight scenes.");
                    var spec = new Table(script); spec.Set("scene", DynValue.NewString(SceneKey(scene)));
                    if (address != null) spec.Set("address", DynValue.NewString(address));
                    manifest.Set(key, DynValue.NewTable(spec));
                }
                if (address == null && FindLoaded(SceneKey(scene), null) != scene) throw new InvalidOperationException("Ambiguous scene identity.");
                return key;
            }
            var records = new Dictionary<Transform, string>();
            var byKey = new SortedDictionary<string, EntityRecord>(StringComparer.Ordinal);
            foreach (var pair in refs.Pairs)
            {
                var key = PersistenceService.RecordName(pair.Key); var record = entities.Resolve(pair.Value);
                ExecutionPolicy.RequireOwnership(record.Scope);
                if (!record.Owned || record.PendingPublication || (!multi && record.Object.scene != current) || !records.TryAdd(record.Object.transform, key)) throw new ArgumentException("Expected unique published owned entities in the selected scenes.");
                NetworkAuthority.RequireLocalHierarchy(record.Object);
                byKey.Add(key, record);
            }
            var rows = new Table(script);
            foreach (var pair in byKey)
            {
                var record = pair.Value; var root = record.Object; var transform = root.transform;
                var row = new Table(script);
                if (extended) row.Set("sceneKey", DynValue.NewString(AddScene(root.scene)));
                row.Set("name", DynValue.NewString(root.name)); row.Set("active", DynValue.NewBoolean(root.activeSelf));
                row.Set("layer", DynValue.NewNumber(root.layer));
                row.Set("position", Vector(script, transform.localPosition)); row.Set("rotation", Rotation(script, transform.localRotation)); row.Set("scale", Vector(script, transform.localScale));
                if (transform.parent != null)
                {
                    if (!records.TryGetValue(transform.parent, out var parent)) throw new InvalidOperationException("Archive parent must have its own stable ID: " + pair.Key);
                    row.Set("parent", DynValue.NewString(parent));
                }
                var character = characters.FindNative(root);
                if (character != null)
                {
                    if (transform.parent != null || !root.activeInHierarchy || !character.Control.MutationReady || !character.Locomotion.Alive || character.Control.Abilities().Any(a => a.IsActive) || character.Control.Effects().Any(e => e.IsActive))
                        throw new InvalidOperationException("Character archive requires a live, active idle root.");
                    row.Set("kind", DynValue.NewString("character"));
                    if (extended) row.Set("live", CharacterLiveState.Capture(script, character, characters.ExportRecipe(character, DynValue.Nil), archive: true));
                    else
                    {
                        row.Set("source", characters.ExportRecipe(character, DynValue.Nil));
                        if (character.Inventory.Available) character.Inventory.CaptureArchiveLoadout(row);
                        else if (root.GetComponent<Opsive.UltimateCharacterController.Inventory.InventoryBase>() != null) throw new InvalidOperationException("Character inventory is not ready.");
                        row.Set("attributes", CaptureAttributes(script, character.Locomotion));
                    }
                }
                else
                {
                    if (root.GetComponent<UltimateCharacterLocomotion>() != null) throw new InvalidOperationException("Register the native character before capturing it.");
                    var prefab = record.Lease != null && record.Lease.Type == "instance";
                    row.Set("kind", DynValue.NewString(prefab ? "prefab" : "empty"));
                    if (prefab) row.Set("source", DynValue.NewString(record.Lease.Address));
                    ValidateHierarchy(root, records, prefab);
                    row.Set("body", WorldArchivePhysics.Capture(script, root));
                    row.Set("native", WorldArchiveNative.Capture(script, root, records, prefab));
                    row.Set("joints", WorldArchiveJoints.Capture(script, root, records));
                    row.Set("articulation", WorldArchiveArticulations.Capture(script, root));
                    if (!prefab) row.Set("colliders", WorldArchivePhysics.CaptureColliders(script, root));
                }
                row.Set("components", CaptureComponents(record));
                row.Set("behavior", behaviors.CaptureWorldGraph(record, DynValue.NewTable(refs)));
                rows.Set(pair.Key, DynValue.NewTable(row));
            }
            var archive = new Table(script);
            archive.Set("schema", DynValue.NewNumber(extended ? 2 : 1)); archive.Set("scene", DynValue.NewString(SceneKey(current))); archive.Set("entities", DynValue.NewTable(rows));
            if (extended) { archive.Set("scenes", DynValue.NewTable(manifest)); archive.Set("activeScene", DynValue.NewString(activeKey)); }
            var address = scenes.ArchiveAddress(current);
            if (address != null) archive.Set("sceneAddress", DynValue.NewString(address));
            archive.Set("data", LuaDataCodec.Copy(script, options.Get("data")));
            var result = DynValue.NewTable(archive);
            Parse(result); return LuaDataCodec.Copy(script, result);
        }

        private static void ValidateHierarchy(GameObject root, Dictionary<Transform, string> tracked, bool prefab)
        {
            if (root.GetComponent<Rigidbody>() != null && root.GetComponent<Rigidbody2D>() != null) throw new InvalidOperationException("Mixed physics body dimensions are unsupported.");
            foreach (var transform in root.GetComponentsInChildren<Transform>(true))
            {
                if (transform != root.transform)
                {
                    var parent = transform;
                    while (parent != root.transform && !tracked.ContainsKey(parent)) parent = parent.parent;
                    if (parent != root.transform) continue;
                    if (!prefab) throw new InvalidOperationException("Generated descendants require stable IDs.");
                    if (transform.GetComponent<Rigidbody>() != null || transform.GetComponent<Rigidbody2D>() != null || transform.GetComponent<UltimateCharacterLocomotion>() != null)
                        throw new InvalidOperationException("Untracked prefab child body or character state is unsupported.");
                }
                foreach (var component in transform.GetComponents<Component>())
                {
                    if (component == null || (component is Joint && !(transform == root.transform && WorldArchiveJoints.Supported(component))) || component is Joint2D || (component is ArticulationBody && (prefab || transform != root.transform))) throw new InvalidOperationException("Unsupported native scripts, joints or articulation layout require explicit reconstruction.");
                    if (!prefab && !(component is Transform || component is EntityRelay || component is Rigidbody || component is Rigidbody2D || component is BehaviorGraphAgent || component is BehaviorSignalRelay || component is Light || component is ArticulationBody || WorldArchiveJoints.Supported(component) || WorldArchivePhysics.SimpleCollider(component)))
                        throw new InvalidOperationException("Generated entity contains an unsupported native component: " + component.GetType().Name);
                }
            }
        }

        private DynValue CaptureComponents(EntityRecord record)
        {
            var result = new Table(script); var names = new HashSet<string>(StringComparer.Ordinal); var index = 0;
            foreach (var component in record.Scripts.Where(value => !value.Removed))
            {
                if (++index > 32 || !names.Add(component.Module) || !components.TryGetValue(component.Module, out var definition) || definition != component.Definition)
                    throw new InvalidOperationException("Register a unique trusted archive component definition: " + component.Module);
                var row = new Table(script); var state = new Table(script);
                foreach (var pair in component.Self.Table.Pairs)
                    if (pair.Key.Type != DataType.String || pair.Key.String != "entity" && pair.Key.String != "config") state.Set(pair.Key, pair.Value);
                row.Set("module", DynValue.NewString(component.Module)); row.Set("enabled", DynValue.NewBoolean(component.Enabled));
                row.Set("config", component.Self.Table.Get("config")); row.Set("state", DynValue.NewTable(state));
                result.Set(index, LuaDataCodec.Copy(script, DynValue.NewTable(row)));
            }
            return DynValue.NewTable(result);
        }

        internal static DynValue CaptureAttributes(Script script, UltimateCharacterLocomotion locomotion)
        {
            var rows = new Table(script); var index = 0;
            var attributes = locomotion.GetComponent<AttributeManager>()?.Attributes ?? Array.Empty<NativeAttribute>();
            if (attributes.Length > 32 || attributes.Any(a => a == null)) throw new InvalidOperationException("Invalid native attribute roster.");
            foreach (var attribute in attributes.OrderBy(value => value.Name, StringComparer.Ordinal))
            {
                var row = new Table(script); row.Set("name", DynValue.NewString(attribute.Name));
                row.Set("min", DynValue.NewNumber(attribute.MinValue)); row.Set("max", DynValue.NewNumber(attribute.MaxValue)); row.Set("value", DynValue.NewNumber(attribute.Value));
                rows.Set(++index, DynValue.NewTable(row));
            }
            return DynValue.NewTable(rows);
        }

        internal static void ValidateAttributes(Table rows)
        {
            Dense(rows, 32); var names = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 1; i <= rows.Length; i++)
            {
                var row = Table(rows.Get(i)); Keys(row, "name", "min", "max", "value");
                var min = Number(row.Get("min")); var max = Number(row.Get("max")); var value = Number(row.Get("value"));
                if (!names.Add(String(row.Get("name"))) || min > max || value < min || value > max) throw new ArgumentException("Invalid archive attribute.");
            }
        }

        internal static void RestoreAttributes(UltimateCharacterLocomotion locomotion, Table rows)
        {
            var manager = locomotion.GetComponent<AttributeManager>(); var health = locomotion.GetComponent<Health>();
            var attributes = manager?.Attributes ?? Array.Empty<NativeAttribute>();
            if (attributes.Length != rows.Length) throw new InvalidOperationException("Character attribute roster mismatch.");
            var changes = new List<(NativeAttribute Attribute, float Value)>();
            for (var i = 1; i <= rows.Length; i++)
            {
                var row = Table(rows.Get(i)); var attribute = manager?.GetAttribute(String(row.Get("name"))) ?? throw new InvalidOperationException("Missing character attribute.");
                var value = Number(row.Get("value"));
                if (attribute.MinValue != Number(row.Get("min")) || attribute.MaxValue != Number(row.Get("max")) || health != null && attribute == health.HealthAttribute && value <= attribute.MinValue) throw new InvalidOperationException("Character attribute bounds mismatch or dead state.");
                changes.Add((attribute, value));
            }
            foreach (var change in changes) change.Attribute.Value = change.Value;
            if (health != null && !health.IsAlive()) throw new InvalidOperationException("Character must remain alive.");
        }

        private Plan Parse(DynValue input)
        {
            var archive = Table(LuaDataCodec.Copy(script, input)); Keys(archive, "schema", "scene", "sceneAddress", "entities", "data", "scenes", "activeScene"); var schema = Int(archive.Get("schema"), 1, 2);
            var plan = new Plan { Scene = String(archive.Get("scene")), SceneAddress = archive.Get("sceneAddress").IsNil() ? null : String(archive.Get("sceneAddress")), Data = archive.Get("data") };
            if (schema == 1)
            {
                if (!archive.Get("scenes").IsNil() || !archive.Get("activeScene").IsNil()) throw new ArgumentException("Unexpected multi-scene fields.");
                plan.Active = "legacy";
                plan.Scenes.Add(plan.Active, new ScenePlan(plan.Scene, plan.SceneAddress));
            }
            else
            {
                var manifest = Table(archive.Get("scenes"));
                if (manifest.Pairs.Count() < 1 || manifest.Pairs.Count() > 8) throw new ArgumentException("Invalid scene manifest size.");
                var identities = new HashSet<string>(StringComparer.Ordinal);
                foreach (var pair in manifest.Pairs)
                {
                    var key = Text(pair.Key, 512); var spec = Table(pair.Value); Keys(spec, "scene", "address");
                    var identity = String(spec.Get("scene")); var address = spec.Get("address").IsNil() ? null : String(spec.Get("address"));
                    if (!identities.Add(address == null ? "scene:" + identity : "address:" + address)) throw new ArgumentException("Duplicate scene manifest source.");
                    plan.Scenes.Add(key, new ScenePlan(identity, address));
                }
                plan.Active = String(archive.Get("activeScene"));
                if (!plan.Scenes.TryGetValue(plan.Active, out var selected) || selected.Identity != plan.Scene || selected.Address != plan.SceneAddress) throw new ArgumentException("Active scene manifest mismatch.");
            }
            var rows = Table(archive.Get("entities"));
            if (rows.Pairs.Count() > 128) throw new ArgumentException("Too many archive entities.");
            foreach (var pair in rows.Pairs)
            {
                var key = PersistenceService.RecordName(pair.Key); var row = Table(pair.Value);
                Keys(row, "kind", "source", "name", "active", "layer", "position", "rotation", "scale", "parent", "body", "colliders", "items", "stacks", "equipment", "itemRules", "attributes", "components", "behavior", "live", "native", "joints", "articulation", "sceneKey");
                var sceneKey = schema == 1 ? plan.Active : String(row.Get("sceneKey"));
                if (!plan.Scenes.ContainsKey(sceneKey) || schema == 1 && !row.Get("sceneKey").IsNil()) throw new ArgumentException("Unknown archive scene.");
                var kind = String(row.Get("kind")); String(row.Get("name")); Boolean(row.Get("active")); Int(row.Get("layer"), 0, 31);
                Vector(row.Get("position")); Rotation(row.Get("rotation")); Vector(row.Get("scale"));
                var parent = row.Get("parent").IsNil() ? null : PersistenceService.RecordName(row.Get("parent"));
                if (kind == "character")
                {
                    if (parent != null || !Boolean(row.Get("active")) || !row.Get("body").IsNil() || !row.Get("colliders").IsNil()) throw new ArgumentException("Invalid character archive placement.");
                    if (!row.Get("native").IsNil() || !row.Get("joints").IsNil() || !row.Get("articulation").IsNil()) throw new ArgumentException("Generic native snapshots cannot target characters.");
                    if (!row.Get("live").IsNil())
                    {
                        foreach (var field in new[] { "source", "attributes", "items", "stacks", "equipment", "itemRules" })
                            if (!row.Get(field).IsNil()) throw new ArgumentException("Mixed legacy and live character state.");
                        CharacterLiveState.Parse(script, row.Get("live"));
                    }
                    else
                    {
                        var recipe = CharacterRecipe.Parse(script, row.Get("source"));
                        if (recipe.Definition != null && !recipe.Definition.active || recipe.Spawn.Active == false) throw new ArgumentException("Archived character must be active.");
                        ValidateAttributes(Table(row.Get("attributes")));
                        ValidateLoadout(row);
                    }
                }
                else
                {
                    if (!row.Get("items").IsNil() || !row.Get("stacks").IsNil() || !row.Get("equipment").IsNil() || !row.Get("itemRules").IsNil() || !row.Get("attributes").IsNil()) throw new ArgumentException("Unexpected character fields.");
                    if (!row.Get("live").IsNil()) throw new ArgumentException("Unexpected live character state.");
                    WorldArchivePhysics.Validate(row.Get("body"));
                    WorldArchiveNative.Validate(row.Get("native"), kind == "prefab");
                    WorldArchiveJoints.Validate(row.Get("joints"));
                    WorldArchiveArticulations.Validate(row.Get("articulation"));
                    if (!row.Get("articulation").IsNil() && (kind != "empty" || !row.Get("body").IsNil() || !Boolean(row.Get("active")) || !row.Get("joints").IsNil() && row.Get("joints").Table.Length > 0)) throw new ArgumentException("Articulation requires an active generated entity without ordinary bodies or joints.");
                    if (!row.Get("joints").IsNil() && row.Get("joints").Table.Length > 0 && (row.Get("body").IsNil() || row.Get("body").Table.Get("kind").String != "3d")) throw new ArgumentException("Joints require a 3D body.");
                    if (kind == "empty") { if (!row.Get("source").IsNil()) throw new ArgumentException("Generated entity cannot reference a prefab."); WorldArchivePhysics.ValidateColliders(Table(row.Get("colliders"))); }
                    else if (kind == "prefab") { String(row.Get("source")); if (!row.Get("colliders").IsNil()) throw new ArgumentException("Prefab colliders are authored."); }
                    else throw new ArgumentException("Unsupported archive entity kind.");
                }
                var scripts = Table(row.Get("components")); Dense(scripts, 32); var names = new HashSet<string>();
                foreach (var entry in scripts.Pairs)
                {
                    var component = Table(entry.Value); Keys(component, "module", "enabled", "config", "state");
                    var name = ComponentName(component.Get("module")); Boolean(component.Get("enabled")); Table(component.Get("config")); var state = Table(component.Get("state"));
                    if (!names.Add(name) || !state.Get("entity").IsNil() || !state.Get("config").IsNil()) throw new ArgumentException("Invalid archive component state.");
                }
                if (!row.Get("behavior").IsNil())
                {
                    var graph = Table(row.Get("behavior")); Keys(graph, "definition", "checkpoint", "running"); Table(graph.Get("definition")); Table(graph.Get("checkpoint")); Boolean(graph.Get("running"));
                    if (!Boolean(row.Get("active"))) throw new ArgumentException("Behavior archive requires an active entity.");
                }
                plan.Rows.Add(key, new Entry(key, kind, parent, row, sceneKey));
            }
            var visiting = new HashSet<string>(); var done = new HashSet<string>();
            void Visit(Entry entry)
            {
                if (done.Contains(entry.Key)) return;
                if (!visiting.Add(entry.Key)) throw new ArgumentException("Archive hierarchy cycle.");
                if (entry.Parent != null)
                {
                    if (!plan.Rows.TryGetValue(entry.Parent, out var parent)) throw new ArgumentException("Archive parent is missing.");
                    if (parent.SceneKey != entry.SceneKey) throw new ArgumentException("Archive hierarchy cannot cross scenes.");
                    if (parent.Kind == "character") throw new ArgumentException("Parenting archive entities to native character roots is unsupported.");
                    if (!entry.Row.Get("body").IsNil() && !parent.Row.Get("body").IsNil()) throw new ArgumentException("Nested archive rigidbodies are unsupported.");
                    if (!entry.Row.Get("behavior").IsNil() && !Boolean(parent.Row.Get("active"))) throw new ArgumentException("Behavior parent must be active.");
                    Visit(parent);
                    for (var ancestor = parent; ancestor != null; ancestor = ancestor.Parent == null ? null : plan.Rows[ancestor.Parent])
                    {
                        if (!entry.Row.Get("body").IsNil() && (!ancestor.Row.Get("body").IsNil() || !ancestor.Row.Get("articulation").IsNil())) throw new ArgumentException("Nested archive bodies are unsupported.");
                        if ((!entry.Row.Get("behavior").IsNil() || !entry.Row.Get("articulation").IsNil()) && !Boolean(ancestor.Row.Get("active"))) throw new ArgumentException("Active native state requires an active ancestor hierarchy.");
                    }
                }
                visiting.Remove(entry.Key); done.Add(entry.Key); plan.Order.Add(entry);
            }
            foreach (var entry in plan.Rows.Values)
            {
                Visit(entry);
                var articulation = entry.Row.Get("articulation");
                if (!articulation.IsNil())
                {
                    var root = Boolean(articulation.Table.Get("root"));
                    if (root != (entry.Parent == null) || !root && plan.Rows[entry.Parent].Row.Get("articulation").IsNil()) throw new ArgumentException("Every articulation link requires its immediate parent in the archive.");
                }
                if (entry.Parent != null && !plan.Rows[entry.Parent].Row.Get("articulation").IsNil() && !entry.Row.Get("body").IsNil()) throw new ArgumentException("Ordinary rigidbodies cannot be children of archived articulation links.");
                WorldArchiveJoints.ValidateEndpoints(entry.Row.Get("joints"), entry.Key, entry.SceneKey, key =>
                    plan.Rows.TryGetValue(key, out var endpoint) && endpoint.Kind != "character" && endpoint.SceneKey == entry.SceneKey && !endpoint.Row.Get("body").IsNil() && endpoint.Row.Get("body").Table.Get("kind").String == "3d");
            }
            return plan;
        }

        /// <summary>Shared portable inventory envelope validation for world and character snapshots.</summary>
        internal static void ValidateLoadout(Table row)
        {
            if (row.Get("items").IsNil() != row.Get("stacks").IsNil() || row.Get("items").IsNil() != row.Get("equipment").IsNil()) throw new ArgumentException("Incomplete archive loadout.");
            if (row.Get("items").IsNil() && !row.Get("itemRules").IsNil()) throw new ArgumentException("Item rules require inventory state.");
            if (!row.Get("items").IsNil())
            {
                Dense(Table(row.Get("items")), 16); Dense(Table(row.Get("stacks")), 32); ValidateEquipment(Table(row.Get("equipment")));
                var ids = new Horizen.Characters.Inventory.ItemInstanceIdentity.Roster();
                foreach (var item in Table(row.Get("items")).Pairs)
                {
                    var recipe = Table(item.Value); Int(recipe.Get("schema"), 1, 1);
                    var id = ItemId(Table(recipe.Get("options")).Get("definition"));
                    if (recipe.Get("state").IsNil()) throw new ArgumentException("Archive item requires a stateful recipe.");
                    ids.AddItem(id, recipe);
                    Dense(Table(recipe.Get("definitions")), 32);
                }
                foreach (var stack in Table(row.Get("stacks")).Pairs)
                {
                    var entry = Table(stack.Value); Keys(entry, "definition", "amount");
                    ids.AddStack(ItemId(Table(entry.Get("definition")).Get("id")));
                    Int(entry.Get("amount"), 1, 1000000);
                }
                if (!row.Get("itemRules").IsNil())
                {
                    var rules = Table(row.Get("itemRules")); Dense(rules, 128); var names = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var pair in rules.Pairs)
                    {
                        var rule = Table(pair.Value); Keys(rule, "name", "group", "category", "items");
                        if (!names.Add(String(rule.Get("name")))) throw new ArgumentException("Duplicate archive rule name.");
                        Int(rule.Get("group"), 0, 31);
                        var category = rule.Get("category");
                        if (category.Type != DataType.Number || category.Number < 0 || category.Number > uint.MaxValue || Math.Truncate(category.Number) != category.Number) throw new ArgumentException("Invalid rule category.");
                        var entries = Table(rule.Get("items")); Dense(entries, 64); var slots = new HashSet<int>();
                        if (entries.Length == 0) throw new ArgumentException("Empty archive rule.");
                        foreach (var item in entries.Pairs)
                        {
                            var entry = Table(item.Value); Keys(entry, "slot", "definition");
                            if (!slots.Add(Int(entry.Get("slot"), 0, 63))) throw new ArgumentException("Duplicate archive rule slot.");
                            var definition = Table(entry.Get("definition")); Keys(definition, "id", "name", "capacity", "local", "categories");
                            ItemId(definition.Get("id")); String(definition.Get("name")); Int(definition.Get("capacity"), 1, 1000000); Boolean(definition.Get("local")); Dense(Table(definition.Get("categories")), 32);
                        }
                    }
                }
            }
        }

        private static void ValidateEquipment(Table input)
        {
            Keys(input, "groups", "slots");
            var groups = Table(input.Get("groups")); var slots = Table(input.Get("slots")); Dense(groups, 32); Dense(slots, 64);
            void Id(DynValue value)
            {
                if (value.Type != DataType.Number || value.Number < 0 || value.Number > uint.MaxValue || Math.Truncate(value.Number) != value.Number) throw new ArgumentException("Invalid equipment identity.");
            }
            foreach (var pair in slots.Pairs) Id(pair.Value);
            foreach (var pair in groups.Pairs)
            {
                var row = Table(pair.Value); Id(row.Get("category"));
                if (Boolean(row.Get("active")))
                {
                    Keys(row, "category", "active", "state", "slots"); Text(row.Get("state"), 512); var items = Table(row.Get("slots")); Dense(items, 64);
                    foreach (var item in items.Pairs) Id(item.Value);
                }
                else Keys(row, "category", "active");
            }
        }

        private static string ComponentName(DynValue value)
        {
            var name = String(value);
            if (name.Length > 128) throw new ArgumentException("Archive component name exceeds 128 characters.");
            return name;
        }

        private static uint ItemId(DynValue value)
        {
            if (value.Type != DataType.Number || value.Number < 1 || value.Number > uint.MaxValue || Math.Truncate(value.Number) != value.Number) throw new ArgumentException("Invalid archive item ID.");
            return (uint)value.Number;
        }

        /// <summary>Builds candidates asynchronously, applies references only after all stable IDs exist, and releases candidates on failure.</summary>
        private DynValue Restore(DynValue input, ResourceScope owner)
        {
            RequireIdle(); var plan = Parse(input); var previous = SceneManager.GetActiveScene(); var scene = previous;
            var multi = plan.Scenes.Count > 1;
            var needsScene = multi || SceneKey(previous) != plan.Scene || plan.SceneAddress != null && scenes.ArchiveAddress(previous) != plan.SceneAddress;
            if (scenes.SceneFor(owner).IsValid() && (needsScene || scenes.SceneFor(owner) != previous)) throw new InvalidOperationException("Cross-scene reconstruction requires a game-owned scope.");
            foreach (var target in plan.Scenes.Values)
            {
                target.Native = FindLoaded(target.Identity, target.Address);
                if (!target.Native.IsValid() && target.Address == null) throw new InvalidOperationException("Load the archived non-Addressable scene before restoring: " + target.Identity);
            }
            var scenePlans = plan.Scenes.Values.ToArray(); var sceneIndex = 0; LuaOperation sceneOperation = null;
            var opened = new List<string>();
            foreach (var entry in plan.Order)
                foreach (var item in Table(entry.Row.Get("components")).Pairs)
                    if (!components.ContainsKey(String(Table(item.Value).Get("module")))) throw new InvalidOperationException("Register archive component definitions before restore.");
            var lifetime = (needsScene ? owner : entities.CreationScope(owner)).CreateChild("world-archive");
            var references = new Table(script); var componentHandles = new Table(script); var committed = false; restoring = true;
            LuaOperation creation = null, itemOperation = null, outer = null; var index = 0; var itemIndex = 1; var deadline = scheduler.RealTime + 120;
            try
            {
                outer = scheduler.CreateOperation(lifetime, operation =>
                {
                    if (NetworkAuthority.SessionActive || scheduler.RealTime >= deadline) throw new InvalidOperationException("World restoration interrupted or timed out.");
                    if (sceneIndex < scenePlans.Length)
                    {
                        var target = scenePlans[sceneIndex];
                        if (!target.Native.IsValid())
                        {
                            if (sceneOperation == null)
                            {
                                if (SceneManager.GetActiveScene() != scene || scenes.HasPendingOperations) throw new InvalidOperationException("Unexpected scene operation.");
                                if (!scenes.ArchiveSceneLoaded(target.Address)) opened.Add(target.Address);
                                sceneOperation = scenes.OpenArchiveScene(target.Address, lifetime); return;
                            }
                            if (!Ready(sceneOperation)) return;
                            target.Native = FindLoaded(target.Identity, target.Address);
                            if (!target.Native.IsValid()) throw new InvalidOperationException("Archived scene identity mismatch.");
                            sceneOperation = null;
                            scene = SceneManager.GetActiveScene();
                        }
                        if (SceneManager.GetActiveScene() != scene || !target.Native.isLoaded) throw new InvalidOperationException("Scene changed during archive loading.");
                        var sceneOwner = scenes.ScopeFor(target.Native);
                        if (sceneOwner != null && !lifetime.IsWithin(sceneOwner)) lifetime.Track(sceneOwner.TrackDependency(lifetime));
                        sceneIndex++; return;
                    }
                    if (scenes.HasPendingOperations || SceneManager.GetActiveScene() != scene || plan.Scenes.Values.Any(target => !target.Native.isLoaded)) throw new InvalidOperationException("World restoration interrupted by a scene change.");
                    if (index < plan.Order.Count)
                    {
                        var entry = plan.Order[index]; var row = entry.Row;
                        var targetScene = plan.Scenes[entry.SceneKey].Native;
                        if (scene != targetScene)
                        {
                            if (!SceneManager.SetActiveScene(targetScene)) throw new InvalidOperationException("Could not select archive construction scene.");
                            scene = targetScene;
                        }
                        if (entry.Record == null)
                        {
                            if (entry.Kind == "empty") entry.Record = entities.Create(String(row.Get("name")), lifetime, false, publish: false);
                            else
                            {
                                if (creation == null)
                                {
                                    creation = entry.Kind == "character" ? (!row.Get("live").IsNil() ? characters.RestoreLive(row.Get("live"), DynValue.Nil, lifetime, publish: false) : characters.CreateRecipe(row.Get("source"), lifetime, publish: false)) : assets.Instantiate(String(row.Get("source")), lifetime, lease =>
                                    {
                                        var record = entities.Register((GameObject)lease.Value, lifetime, true, lease, publish: false);
                                        record.Object.SetActive(false); return record.Handle;
                                    });
                                    return;
                                }
                                if (!Ready(creation)) return;
                                entry.Record = entities.Resolve(creation.Result); creation = null;
                            }
                            if (entry.Record.Object.scene != scene) throw new InvalidOperationException("Candidate was created in the wrong scene.");
                            references.Set(entry.Key, entry.Record.Handle);
                            if (entry.Kind != "character")
                            {
                                var root = entry.Record.Object; root.SetActive(false);
                                ValidateHierarchy(root, new Dictionary<Transform, string>(), entry.Kind == "prefab");
                                if (entry.Kind == "empty") WorldArchivePhysics.BuildColliders(root, Table(row.Get("colliders")), entry.Record.Scope);
                                WorldArchiveNative.Restore(root, row.Get("native"), entry.Kind == "prefab");
                                WorldArchivePhysics.Prepare(root, row.Get("body"), entry.Kind == "empty");
                            }
                        }
                        if (entry.Kind == "character" && row.Get("live").IsNil())
                        {
                            var character = characters.Resolve(entry.Record.Handle);
                            if (!character.Control.MutationReady) return;
                            if (!row.Get("items").IsNil())
                            {
                                if (!character.Inventory.Available) return;
                                var items = Table(row.Get("items"));
                                if (itemOperation != null) { if (!Ready(itemOperation)) return; itemOperation = null; itemIndex++; }
                                if (itemIndex <= items.Length) { itemOperation = scheduler.Resolve(character.Inventory.BuildNetworkItem(items.Get(itemIndex), null)); return; }
                                character.Inventory.RestoreArchiveStacks(Table(row.Get("stacks")));
                                character.Inventory.RestoreArchiveEquipment(row);
                            }
                            else if (character.Inventory.Available) throw new InvalidOperationException("Character inventory roster mismatch.");
                            RestoreAttributes(character.Locomotion, Table(row.Get("attributes")));
                        }
                        index++; itemIndex = 1; return;
                    }
                    // Final placement and state are applied in a single scheduler poll, after all asset operations finish.
                    foreach (var entry in plan.Order)
                    {
                        var record = entry.Record; if (!record.Alive) throw new InvalidOperationException("Candidate entity was destroyed.");
                        var row = entry.Row; var root = record.Object; var transform = root.transform;
                        if (entry.Parent != null) EntityBindings.Parent(entities, record, references.Get(entry.Parent), false);
                        root.name = String(row.Get("name")); root.layer = Int(row.Get("layer"), 0, 31); transform.localScale = Vector(row.Get("scale"));
                        if (entry.Kind == "character") characters.Resolve(record.Handle).Locomotion.SetPositionAndRotation(Vector(row.Get("position")), Rotation(row.Get("rotation")));
                        else transform.SetLocalPositionAndRotation(Vector(row.Get("position")), Rotation(row.Get("rotation")));
                    }
                    foreach (var entry in plan.Order)
                        if (entry.Kind != "character") WorldArchiveArticulations.Prepare(entry.Record.Object, entry.Row.Get("articulation"));
                    foreach (var entry in plan.Order)
                        if (entry.Kind != "character") WorldArchiveJoints.Restore(entry.Record, entry.Row.Get("joints"), key => plan.Rows[key].Record, entry.Kind == "prefab");
                    var activeScene = plan.Scenes[plan.Active].Native;
                    if (SceneManager.GetActiveScene() != activeScene && !SceneManager.SetActiveScene(activeScene))
                        throw new InvalidOperationException("Could not activate archived scene.");
                    foreach (var entry in plan.Order) entry.Record.Object.SetActive(Boolean(entry.Row.Get("active")));
                    foreach (var entry in plan.Order)
                    {
                        if (entry.Kind != "character")
                        {
                            WorldArchivePhysics.Finish(entry.Record.Object, entry.Row.Get("body"));
                            WorldArchiveArticulations.Finish(entry.Record.Object, entry.Row.Get("articulation"));
                        }
                        componentHandles.Set(entry.Key, RestoreComponents(entry.Record, Table(entry.Row.Get("components"))));
                        if (!entry.Row.Get("behavior").IsNil()) behaviors.RestoreWorldGraph(entry.Record, Table(entry.Row.Get("behavior")), DynValue.NewTable(references), lifetime);
                    }
                    foreach (var entry in plan.Order)
                        if (!entry.Row.Get("behavior").IsNil() && Boolean(entry.Row.Get("behavior").Table.Get("running"))) behaviors.StartWorldGraph(entry.Record);
                    var result = new Table(script); result.Set("entities", DynValue.NewTable(references)); result.Set("components", DynValue.NewTable(componentHandles)); result.Set("data", plan.Data);
                    Bind(result, "close", 1, 1, a => { if (a[0].Type != DataType.Table || a[0].Table != result) throw new ArgumentException("Expected archive world handle."); lifetime.CloseFromScript(); return DynValue.True; });
                    operation.RequireCommit();
                    var published = plan.Order.Where(entry => entry.Kind == "character").Select(entry => characters.Resolve(entry.Record.Handle)).ToArray();
                    entities.Events.EmitBatch(published.Select(record => ("global:character.created", record.Entity.Handle)));
                    foreach (var record in published) record.PendingRecipe = false;
                    foreach (var entry in plan.Order) entry.Record.PendingPublication = false;
                    committed = true; operation.Complete(DynValue.NewTable(result));
                }, () =>
                {
                    try
                    {
                        if (!committed || outer?.Error != null)
                        {
                            try { lifetime.Dispose(); }
                            finally
                            {
                                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                                var failures = new List<Exception>();
                                foreach (var address in opened.AsEnumerable().Reverse())
                                    try { scenes.RollbackArchiveScene(address, true, previous); } catch (Exception error) { failures.Add(error); }
                                if (failures.Count > 0) throw new AggregateException("World scene rollback incomplete.", failures);
                            }
                        }
                    }
                    finally { restoring = false; }
                });
                return scheduler.Token(outer);
            }
            catch { restoring = false; lifetime.Dispose(); throw; }
        }

        private DynValue RestoreComponents(EntityRecord record, Table rows)
        {
            var result = new Table(script);
            for (var i = 1; i <= rows.Length; i++)
            {
                var row = Table(rows.Get(i)); var module = String(row.Get("module"));
                var handle = entities.Attach(record, module, DynValue.NewTable(components[module]), row.Get("config"));
                var instance = entities.ResolveScript(handle, record); instance.Enabled = Boolean(row.Get("enabled"));
                foreach (var pair in Table(row.Get("state")).Pairs) instance.Self.Table.Set(pair.Key, pair.Value);
                result.Set(module, handle);
            }
            return DynValue.NewTable(result);
        }

        private static bool Ready(LuaOperation operation)
        {
            if (!operation.IsDone) return false;
            if (operation.Error != null) throw new InvalidOperationException(operation.Error);
            return true;
        }

        private Scene FindLoaded(string identity, string address)
        {
            Scene result = default;
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var candidate = SceneManager.GetSceneAt(i);
                if (!candidate.isLoaded || SceneKey(candidate) != identity || scenes.ArchiveAddress(candidate) != address) continue;
                if (result.IsValid()) throw new InvalidOperationException("Ambiguous loaded scene identity: " + identity);
                result = candidate;
            }
            return result;
        }

        private sealed class ScenePlan
        {
            internal readonly string Identity, Address;
            internal Scene Native;
            internal ScenePlan(string identity, string address) { Identity = identity; Address = address; }
        }

        private sealed class Plan
        {
            internal string Scene, SceneAddress, Active;
            internal readonly SortedDictionary<string, ScenePlan> Scenes = new SortedDictionary<string, ScenePlan>(StringComparer.Ordinal);
            internal DynValue Data;
            internal readonly SortedDictionary<string, Entry> Rows = new SortedDictionary<string, Entry>(StringComparer.Ordinal);
            internal readonly List<Entry> Order = new List<Entry>();
        }

        private sealed class Entry
        {
            internal readonly string Key, Kind, Parent, SceneKey;
            internal readonly Table Row;
            internal EntityRecord Record;
            internal Entry(string key, string kind, string parent, Table row, string sceneKey) { Key = key; Kind = kind; Parent = parent; Row = row; SceneKey = sceneKey; }
        }
    }
}
