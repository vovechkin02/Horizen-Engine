using System;
using System.Linq;
using Horizen.Entities;
using Horizen.Characters.Control;
using Horizen.Characters.Construction;
using Horizen.Characters.Presentation;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters
{
    /// <summary>Exposes character construction and identity without leaking native CLR objects to Lua.</summary>
    internal sealed class CharacterBindings
    {
        private readonly Script script;
        private readonly CharacterService characters;
        private readonly EntityService entities;
        private readonly LuaScheduler scheduler;
        private readonly Func<CallbackArguments, int, ResourceScope> scope;
        internal CharacterBindings(Script script, CharacterService characters, EntityService entities, LuaScheduler scheduler, Func<CallbackArguments, int, ResourceScope> scope)
        { this.script = script; this.characters = characters; this.entities = entities; this.scheduler = scheduler; this.scope = scope; }

        internal void Register()
        {
            var module = new Table(script);
            script.Globals.Set("Character", DynValue.NewTable(module));
            CharacterControlBindings.RegisterCatalog(script, module);
            var items = new Table(script);
            script.Globals.Set("Item", DynValue.NewTable(items));
            Bind(items, "create", 2, 2, args => { var record = characters.Resolve(args[0]); Horizen.Networking.NetworkAuthority.RequireScriptMutation(record.Entity); return record.Inventory.CreateItem(Table(args[1])); });
            Bind(items, "createDefinition", 2, 2, args => { var record = characters.Resolve(args[0]); Horizen.Networking.NetworkAuthority.RequireScriptMutation(record.Entity); return record.Inventory.CreateDefinition(Table(args[1])); });
            Bind(module, "create", 1, 2, args => scheduler.Token(characters.Create(Parse(Table(args[0])), null, scope(args, 1))));
            Bind(module, "fromTemplate", 1, 2, args => scheduler.Token(characters.Create(null, String(args[0]), scope(args, 1))));
            Bind(module, "clone", 1, 3, args => scheduler.Token(characters.Clone(characters.Resolve(args[0]), ParseSpawn(args.Count > 1 ? args[1] : DynValue.Nil), scope(args, 2))));
            Bind(module, "captureState", 1, 2, args => characters.CaptureLive(characters.Resolve(args[0]), args.Count == 2 ? args[1] : DynValue.Nil));
            Bind(module, "validateState", 1, 1, args => characters.ValidateLive(args[0]));
            Bind(module, "restoreState", 1, 3, args => scheduler.Token(characters.RestoreLive(args[0], args.Count > 1 ? args[1] : DynValue.Nil, scope(args, 2))));
            Bind(module, "cloneLive", 1, 3, args => scheduler.Token(characters.CloneLive(characters.Resolve(args[0]), args.Count > 1 ? args[1] : DynValue.Nil, scope(args, 2))));
            Bind(module, "rebuildLive", 2, 4, args => scheduler.Token(characters.RebuildLive(characters.Resolve(args[0]), args[1], args.Count > 2 ? args[2] : DynValue.Nil, scope(args, 3))));
            Bind(module, "setControllerMode", 2, 2, args => { characters.SetControllerMode(characters.Resolve(args[0]), String(args[1])); return DynValue.True; });
            Bind(module, "convertControllerLive", 2, 3, args => scheduler.Token(characters.ConvertControllerLive(characters.Resolve(args[0]), Table(args[1]), scope(args, 2))));
            Bind(module, "editRecipe", 2, 2, args => characters.EditRecipe(args[0], Table(args[1])));
            Bind(module, "exportAuthoredRecipe", 2, 3, args => characters.ExportAuthored(characters.Resolve(args[0]), String(args[1]), args.Count == 3 ? args[2] : DynValue.Nil));
            Bind(module, "getDefinition", 1, 1, args => DynValue.NewString(JsonUtility.ToJson(characters.CopyDefinition(characters.Resolve(args[0])))));
            Bind(module, "createFromDefinition", 1, 2, args =>
            {
                var json = args[0].Type == DataType.String ? args[0].String : throw new ArgumentException("Expected construction definition JSON.");
                if (json.Length > 262144) throw new ArgumentException("Construction definition exceeds size limit.");
                var definition = JsonUtility.FromJson<CharacterDefinition>(json) ?? throw new ArgumentException("Invalid construction definition.");
                definition.Validate();
                return scheduler.Token(characters.Create(definition, null, scope(args, 1)));
            });
            Bind(module, "makeRecipe", 1, 1, args => CharacterRecipe.Make(script, Parse(Table(args[0]))));
            Bind(module, "makePrefabRecipe", 1, 1, args => CharacterRecipe.MakePrefab(script, String(args[0])));
            Bind(module, "validateRecipe", 1, 1, args => { CharacterRecipe.Parse(script, args[0]); return DynValue.True; });
            Bind(module, "createRecipe", 1, 2, args => scheduler.Token(characters.CreateRecipe(args[0], scope(args, 1))));
            Bind(module, "exportRecipe", 1, 2, args => characters.ExportRecipe(characters.Resolve(args[0]), args.Count == 2 ? args[1] : DynValue.Nil));
            Bind(module, "inspectNativeValues", 1, 1, args => CharacterRecipe.InspectValues(script, characters.Resolve(args[0])));
            Bind(module, "inspectConfiguration", 1, 1, args => CharacterRecipe.Inspect(script, characters.Resolve(args[0])));
            Bind(module, "captureConfiguration", 2, 2, args => CharacterRecipe.Capture(script, characters.Resolve(args[0]), Table(args[1])));
            Bind(module, "rebuild", 2, 3, args => scheduler.Token(characters.Rebuild(characters.Resolve(args[0]), args[1], scope(args, 2))));
            Bind(module, "convertController", 2, 3, args => scheduler.Token(characters.ConvertController(characters.Resolve(args[0]), Table(args[1]), scope(args, 2))));
            Bind(module, "reconfigure", 2, 2, args => { CharacterReconfiguration.Apply(characters.Resolve(args[0]), Table(args[1])); return DynValue.True; });
            Bind(module, "spawn", 1, 3, args => scheduler.Token(characters.Spawn(String(args[0]), ParseSpawn(args.Count > 1 ? args[1] : DynValue.Nil), scope(args, 2))));
            Bind(module, "attach", 1, 2, args => characters.Attach(entities.Resolve(args[0]), args.Count == 2 ? String(args[1]) : null));
            Bind(module, "find", 1, 1, args => characters.Find(String(args[0])));
            Bind(module, "findByName", 1, 1, args => characters.FindByName(String(args[0])));
            Bind(module, "exists", 1, 1, args => DynValue.NewBoolean(!characters.Find(String(args[0])).IsNil()));
            Bind(module, "getAll", 0, 0, args => characters.All());
            Bind(module, "getPlayers", 0, 0, args => characters.All("player"));
            Bind(module, "getNPCs", 0, 0, args => characters.All("ai"));
            Bind(module, "destroy", 1, 1, args =>
            {
                var handle = args[0].Type == DataType.String ? characters.Find(String(args[0])) : args[0];
                if (handle.IsNil()) return DynValue.NewBoolean(false);
                characters.Destroy(characters.Resolve(handle));
                return DynValue.NewBoolean(true);
            });
        }

        internal static void Populate(CharacterService service, CharacterService.Record record, Script script)
        {
            var handle = record.Entity.Handle.Table;
            void Check(CallbackArguments args) { if (service.Resolve(args[0]) != record) throw new ScriptRuntimeException("Expected this character handle."); }
            Bind(handle, "reconfigure", 2, 2, args => { Check(args); CharacterReconfiguration.Apply(record, Table(args[1])); return DynValue.True; });
            Bind(handle, "getCharacterId", 1, 1, args => { Check(args); return DynValue.NewString(record.Id); });
            Bind(handle, "getController", 1, 1, args => { Check(args); return DynValue.NewString(record.Controller); });
            Bind(handle, "isCharacterAlive", 1, 1, args => { Check(args); return DynValue.NewBoolean(record.Locomotion.Alive); });
            Bind(handle, "activate", 1, 1, args => { Check(args); Horizen.Networking.NetworkAuthority.RequireScriptMutation(record.Entity); record.Entity.Object.SetActive(true); return DynValue.Nil; });
            Bind(handle, "deactivate", 1, 1, args => { Check(args); Horizen.Networking.NetworkAuthority.RequireScriptMutation(record.Entity); record.Entity.Object.SetActive(false); return DynValue.Nil; });
            Bind(handle, "teleport", 2, 3, args =>
            {
                Check(args);
                Horizen.Networking.NetworkAuthority.RequireScriptMutation(record.Entity);
                if (!record.Entity.Object.activeInHierarchy) throw new ScriptRuntimeException("Activate the character before teleporting.");
                record.Locomotion.SetPositionAndRotation(Vector(args[1]), args.Count == 3 ? Rotation(args[2]) : record.Entity.Object.transform.rotation);
                return DynValue.Nil;
            });
        }

        internal static CharacterDefinition Parse(Table options)
        {
            var definition = new CharacterDefinition
            {
                id = Text(options, "id"), name = Text(options, "name", "Character"), controller = Text(options, "controller", "ai"),
                perspective = Text(options, "perspective", "firstPerson"), firstPersonMovementType = Text(options, "firstPersonMovementType", "firstPersonCombat"), thirdPersonMovementType = Text(options, "thirdPersonMovementType", "thirdPersonAdventure"), model = Text(options, "model"), animator = Text(options, "animator"),
                input = Text(options, "input"), colliderMaterial = Text(options, "colliderMaterial"), invisibleMaterial = Text(options, "invisibleMaterial"),
                movingPreset = Text(options, "movingPreset"), moveTowardsPreset = Text(options, "moveTowardsPreset"),
                itemCollection = Text(options, "itemCollection"), itemSetRule = Text(options, "itemSetRule"),
                active = Flag(options, "active", true), health = Flag(options, "health", true), standardAbilities = Flag(options, "standardAbilities", true),
                inventory = options.Get("inventory").Type == DataType.Table || Flag(options, "inventory"), ik = Flag(options, "ik"), footEffects = Flag(options, "footEffects"), navigation = Flag(options, "navigation"),
                firstPersonItems = Flag(options, "firstPersonItems"),
                position = options.Get("position").IsNil() ? Vector3.zero : Vector(options.Get("position")),
                rotation = options.Get("rotation").IsNil() ? Quaternion.identity : Rotation(options.Get("rotation"))
            };
            var components = options.Get("components");
            if (!components.IsNil())
            {
                var flags = Table(components);
                definition.health = Flag(flags, "health", definition.health);
                definition.inventory = Flag(flags, "inventory", definition.inventory);
                definition.ik = Flag(flags, "ik", definition.ik);
                definition.footEffects = Flag(flags, "footEffects", definition.footEffects);
                definition.standardAbilities = Flag(flags, "standardAbilities", definition.standardAbilities);
                definition.navigation = Flag(flags, "navigation", definition.navigation);
                definition.ragdoll = Flag(flags, "ragdoll");
            }
            var inventory = options.Get("inventory");
            if (inventory.Type == DataType.Table)
            {
                definition.inventory = true;
                definition.itemCollection = Text(inventory.Table, "collection", definition.itemCollection);
                definition.itemSetRule = Text(inventory.Table, "itemSetRule", definition.itemSetRule);
            }
            if (!options.Get("network").IsNil()) throw new ArgumentException("Dynamic networked construction requires the multiplayer completion pass.");
            var ragdoll = options.Get("ragdoll");
            if (!ragdoll.IsNil())
            {
                definition.ragdoll = ragdoll.Type == DataType.Table || Boolean(ragdoll);
                if (ragdoll.Type == DataType.Table)
                {
                    var config = Table(ragdoll);
                    definition.ragdollSettings = new CharacterRagdollDefinition
                    {
                        mass = Numeric(config, "mass", 70), radiusScale = Numeric(config, "radiusScale", 0.18f),
                        twistLimit = Numeric(config, "twistLimit", 25), swingLimit = Numeric(config, "swingLimit", 45), startOnDeath = Flag(config, "startOnDeath", true),
                        bones = ArrayOf(config, "bones", 64, item => new CharacterRagdollBoneDefinition
                        {
                            path = Text(item, "path"), parent = Text(item, "parent"), center = item.Get("center").IsNil() ? Vector3.zero : Vector(item.Get("center")),
                            direction = item.Get("direction").IsNil() ? 1 : Integer(item.Get("direction")), height = Numeric(item, "height", 0.3f), radius = Numeric(item, "radius", 0.08f), weight = Numeric(item, "weight", 1)
                        })
                    };
                }
            }
            definition.startingPerspective = Text(options, "startingPerspective", definition.perspective == "thirdPerson" ? "thirdPerson" : "firstPerson");
            definition.models = ArrayOf(options, "models", 16, item => new CharacterModelDefinition { model = Text(item, "model"), animator = Text(item, "animator") });
            definition.slots = ArrayOf(options, "slots", 128, item => new CharacterSlotDefinition { path = item.Get("path").IsNil() ? "" : item.Get("path").String ?? throw new ArgumentException("Expected a slot path."), id = Integer(item.Get("id")) });
            definition.arms = ArrayOf(options, "arms", 16, item => new CharacterArmDefinition { model = Text(item, "model"), animator = Text(item, "animator"), modelIndex = item.Get("modelIndex").IsNil() ? 0 : Integer(item.Get("modelIndex")) });
            definition.shieldAttribute = Text(options, "shieldAttribute");
            definition.attributes = ArrayOf(options, "attributes", 64, item => new CharacterAttributeDefinition { name = Text(item, "name"), maximum = item.Get("maximum").IsNil() ? 100 : Number(item.Get("maximum")) });
            definition.Validate();
            return definition;
        }
        internal static CharacterService.SpawnOptions ParseSpawn(DynValue value)
        {
            if (value.IsNil()) return new CharacterService.SpawnOptions();
            var table = Table(value);
            return new CharacterService.SpawnOptions
            {
                Id = Text(table, "id"), Name = Text(table, "name"),
                Position = table.Get("position").IsNil() ? (Vector3?)null : Vector(table.Get("position")),
                Rotation = table.Get("rotation").IsNil() ? (Quaternion?)null : Rotation(table.Get("rotation")),
                Active = table.Get("active").IsNil() ? (bool?)null : Boolean(table.Get("active"))
            };
        }
        private static string Text(Table table, string key, string fallback = null) => table.Get(key).IsNil() ? fallback : String(table.Get(key));
        private static float Numeric(Table table, string key, float fallback) => table.Get(key).IsNil() ? fallback : Number(table.Get(key));
        private static bool Flag(Table table, string key, bool fallback = false) => table.Get(key).IsNil() ? fallback : Boolean(table.Get(key));
        private static int Integer(DynValue value)
        {
            var number = Number(value);
            if (number < 0 || number > 127 || Math.Truncate(number) != number) throw new ArgumentException("Expected integer 0–127.");
            return (int)number;
        }
        private static T[] ArrayOf<T>(Table options, string key, int max, Func<Table, T> parse)
        {
            var value = options.Get(key);
            if (value.IsNil()) return Array.Empty<T>();
            var table = Table(value);
            if (table.MetaTable != null || table.Length > max || table.Pairs.Count() != table.Length) throw new ArgumentException("Expected a contiguous array for " + key);
            var result = new T[table.Length];
            for (var i = 0; i < result.Length; i++) result[i] = parse(Table(table.Get(i + 1)));
            return result;
        }
    }
}
