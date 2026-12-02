using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Lifetimes;
using Horizen.Networking.Characters;
using Horizen.Persistence;
using MoonSharp.Interpreter;
using Opsive.Shared.Inventory;
using Opsive.UltimateCharacterController.Inventory;
using Opsive.UltimateCharacterController.Items;
using Opsive.UltimateCharacterController.Items.Actions;
using Opsive.UltimateCharacterController.Items.Actions.Modules;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters.Inventory
{
    internal sealed partial class CharacterInventory
    {
        private readonly Dictionary<CharacterItem, DynValue> itemRecipes = new Dictionary<CharacterItem, DynValue>();

        private void RequireRecipeMutation(ServerRecipePermit permit = null)
        {
            Check(true);
            RequireOwned();
            if (permit == null) RequireOfflineWorld(); else permit.Require(record);
            ExecutionPolicy.RequireOwnership(record.Entity.Scope);
        }

        /// <summary>Exports a definition identity and its portable, collection-relative configuration.</summary>
        private DynValue DefinitionRecipe(ItemType item)
        {
            var row = new Table(script);
            var categories = new Table(script);
            row.Set("id", DynValue.NewNumber(item.ID));
            row.Set("name", DynValue.NewString(item.name));
            row.Set("capacity", Num(item.Capacity));
            row.Set("local", Bool(runtimeDefinitions.ContainsKey(item.ID)));
            var index = 0;
            foreach (var category in Collection?.Categories ?? Array.Empty<Category>())
                if (category != null && item.CategoryIDs != null && item.CategoryIDs.Contains(category.ID)) categories.Set(++index, DynValue.NewString(category.name));
            if (index != (item.CategoryIDs?.Length ?? 0)) throw new InvalidOperationException("Definition contains an unresolved category.");
            row.Set("categories", DynValue.NewTable(categories));
            return DynValue.NewTable(row);
        }

        private ItemType ValidateDefinitionRecipe(Table row, bool create, ServerRecipePermit permit = null)
        {
            Keys(row, "id", "name", "capacity", "local", "categories");
            var id = row.Get("id");
            if (id.Type != DataType.Number || id.Number < 1 || id.Number > uint.MaxValue || Math.Truncate(id.Number) != id.Number)
                throw new ArgumentException("Invalid definition ID.");
            var name = String(row.Get("name"));
            var capacity = Count(row.Get("capacity"));
            var local = Boolean(row.Get("local"));
            var categories = Table(row.Get("categories"));
            if (categories.MetaTable != null || categories.Length > 32 || categories.Pairs.Count() != categories.Length)
                throw new ArgumentException("Invalid definition categories.");
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 1; i <= categories.Length; i++)
                if (!names.Add(String(categories.Get(i))) || Collection?.GetCategory(String(categories.Get(i))) == null)
                    throw new ArgumentException("Unknown or duplicate category.");
            var item = Resolve(id, false);
            if (item == null)
            {
                if (!create || !local) throw new InvalidOperationException("Import the missing local definition or load the canonical collection first: " + name);
                var options = new Table(script);
                options.Set("id", id); options.Set("name", DynValue.NewString(name));
                options.Set("capacity", Num(capacity)); options.Set("categories", DynValue.NewTable(categories));
                return Resolve(CreateDefinition(options, permit));
            }
            if (item.name != name || item.Capacity != capacity || runtimeDefinitions.ContainsKey(item.ID) != local)
                throw new InvalidOperationException("Definition identity or capacity mismatch: " + name);
            var actual = DefinitionRecipe(item).Table.Get("categories").Table;
            if (!names.SetEquals(actual.Pairs.Select(pair => String(pair.Value)))) throw new InvalidOperationException("Definition category mismatch: " + name);
            return item;
        }

        /// <summary>Normalizes opaque definition handles into IDs before portable data encoding.</summary>
        private DynValue MakeItemRecipe(Table options)
        {
            Keys(options, "definition", "name", "slot", "animatorItemId", "amount", "model", "animator", "firstPerson", "invisibleMaterial", "actions", "thirdPersonModel", "thirdPersonAnimator", "attachments", "dropPrefab", "instanceId");
            ItemInstanceIdentity.ValidateOption(options);
            var item = Resolve(options.Get("definition"));
            var normalized = new Table(script);
            foreach (var pair in options.Pairs) normalized.Set(pair.Key, pair.Value);
            normalized.Set("definition", DynValue.NewNumber(item.ID));
            var dependencies = new Dictionary<uint, ItemType> { [item.ID] = item };
            if (!options.Get("actions").IsNil())
            {
                var input = Table(options.Get("actions"));
                if (input.MetaTable != null || input.Length > 8 || input.Pairs.Count() != input.Length) throw new ArgumentException("Invalid action list.");
                var actions = new Table(script);
                for (var i = 1; i <= input.Length; i++)
                {
                    var action = new Table(script);
                    var sourceAction = Table(input.Get(i));
                    if (sourceAction.MetaTable != null) throw new ArgumentException("Expected plain action options.");
                    foreach (var pair in sourceAction.Pairs) action.Set(pair.Key, pair.Value);
                    if (!action.Get("ammo").IsNil())
                    {
                        var ammo = Resolve(action.Get("ammo"));
                        dependencies[ammo.ID] = ammo;
                        action.Set("ammo", DynValue.NewNumber(ammo.ID));
                    }
                    actions.Set(i, DynValue.NewTable(action));
                }
                normalized.Set("actions", DynValue.NewTable(actions));
            }
            var definitions = new Table(script);
            var index = 0;
            foreach (var dependency in dependencies.Values.OrderBy(value => value.ID)) definitions.Set(++index, DefinitionRecipe(dependency));
            var recipe = new Table(script);
            recipe.Set("schema", Num(1)); recipe.Set("options", DynValue.NewTable(normalized));
            recipe.Set("definitions", DynValue.NewTable(definitions));
            return LuaDataCodec.Copy(script, DynValue.NewTable(recipe));
        }

        private Table ReadItemRecipe(DynValue value)
        {
            var recipe = Table(LuaDataCodec.Copy(script, value));
            Keys(recipe, "schema", "options", "definitions", "state");
            Integer(recipe.Get("schema"), 1, 1);
            var dependencies = Table(recipe.Get("definitions"));
            if (dependencies.Length < 1 || dependencies.Length > 9 || dependencies.Pairs.Count() != dependencies.Length)
                throw new ArgumentException("Invalid recipe dependency list.");
            var seen = new HashSet<uint>();
            for (var i = 1; i <= dependencies.Length; i++)
                if (!seen.Add(ValidateDefinitionRecipe(Table(dependencies.Get(i)), false).ID)) throw new ArgumentException("Duplicate recipe dependency.");
            var options = Table(recipe.Get("options"));
            var normalized = MakeItemRecipe(options).Table.Get("definitions").Table;
            if (normalized.Length != seen.Count || normalized.Pairs.Any(pair => !seen.Contains((uint)pair.Value.Table.Get("id").Number)))
                throw new ArgumentException("Recipe dependency list does not match the construction options.");
            Slot(options.Get("slot"));
            if (!options.Get("amount").IsNil()) Count(options.Get("amount"));
            ParseActions(options.Get("actions"), options.Get("model").IsNil() ? null : String(options.Get("model")));
            ParseAttachments(options.Get("attachments"));
            if (!recipe.Get("state").IsNil()) ValidateStateEnvelope(recipe.Get("state"), options);
            return recipe;
        }

        private DynValue CreateItemRecipe(DynValue value, ServerRecipePermit permit = null, Action validateCommit = null)
        {
            RequireRecipeMutation(permit);
            var recipe = ReadItemRecipe(value);
            var state = recipe.Get("state");
            if (!state.IsNil()) ValidateStateEnvelope(state, Table(recipe.Get("options")));
            return CreateItem(Table(recipe.Get("options")), state.IsNil() && validateCommit == null ? null : new Action<CharacterItem>(item =>
            {
                validateCommit?.Invoke();
                if (!state.IsNil()) RestoreState(item, state, permit);
            }), permit, validateCommit);
        }

        private CharacterItem RecipeItem(DynValue definition, DynValue slot)
        {
            var item = native.GetCharacterItem(Resolve(definition), Slot(slot));
            if (item == null || !ValidItems(item.ItemIdentifier).Contains(item) || native.GetItemIdentifierAmount(item.ItemIdentifier) <= 0 || !itemRecipes.ContainsKey(item))
                throw new InvalidOperationException("Expected a currently owned generated item with a portable recipe.");
            return item;
        }

        private DynValue ExportItemRecipe(CharacterItem item, bool includeState, ServerRecipePermit permit = null, bool allowEquipped = false)
        {
            if (InstanceId(item) == null && OwnedSlots((ItemType)item.ItemIdentifier.GetItemDefinition()) != 1) throw new InvalidOperationException("Export requires a single owned slot for this definition.");
            var recipe = Table(LuaDataCodec.Copy(script, itemRecipes[item]));
            recipe.Get("options").Table.Set("amount", Num(StateAmount(item)));
            if (includeState) recipe.Set("state", CaptureState(item, permit, allowEquipped));
            return DynValue.NewTable(recipe);
        }

        /// <summary>Updates the portable construction recipe after a supported live scalar edit.</summary>
        private void RecordActionEdit(CharacterItemAction action, string key, DynValue value)
        {
            if (!itemRecipes.TryGetValue(action.CharacterItem, out var recipe)) return;
            var options = recipe.Table.Get("options").Table.Get("actions").Table.Get(action.ID + 1).Table;
            options.Set(key, LuaDataCodec.Copy(script, value));
        }

        private void RecordModuleEdit(CharacterItemAction action, ActionModule module, DynValue properties)
        {
            if (!itemRecipes.TryGetValue(action.CharacterItem, out var recipe)) return;
            var group = action.AllModuleGroups.Single(value => value.BaseModules.Contains(module));
            var index = group.BaseModules.ToList().IndexOf(module);
            recipe = LuaDataCodec.Copy(script, recipe);
            var options = recipe.Table.Get("options").Table.Get("actions").Table.Get(action.ID + 1).Table;
            var patches = options.Get("modules").IsNil() ? new Table(script) : options.Get("modules").Table;
            Table row = null;
            foreach (var entry in patches.Pairs)
                if (entry.Value.Table.Get("group").String == group.GetModuleType().Name && entry.Value.Table.Get("index").Number == index) { row = entry.Value.Table; break; }
            if (row == null)
            {
                if (patches.Length >= 32) throw new InvalidOperationException("Portable module patch capacity exceeded.");
                row = new Table(script); row.Set("group", DynValue.NewString(group.GetModuleType().Name)); row.Set("index", Num(index));
                row.Set("type", DynValue.NewString(module.GetType().FullName));
                row.Set("properties", DynValue.NewTable(new Table(script))); patches.Set(patches.Length + 1, DynValue.NewTable(row));
            }
            foreach (var property in Horizen.Characters.Control.CharacterProperties.Prepare(module.GetType(), properties))
            {
                var canonical = property.Property.Name;
                var stored = row.Get("properties").Table;
                foreach (var key in stored.Pairs.Where(pair => pair.Key.Type == DataType.String && pair.Key.String.Equals(canonical, StringComparison.OrdinalIgnoreCase)).Select(pair => pair.Key).ToArray()) stored.Set(key, DynValue.Nil);
                stored.Set(canonical, Horizen.Characters.Control.CharacterProperties.Get(script, module, canonical));
            }
            options.Set("modules", DynValue.NewTable(patches));
            itemRecipes[action.CharacterItem] = LuaDataCodec.Copy(script, recipe);
        }

        private void RegisterRecipeMethods(Table table)
        {
            void Method(string name, int min, int max, Func<CallbackArguments, DynValue> action, bool mutation = false)
            {
                Bind(table, name, min + 1, max + 1, args =>
                {
                    if (args[0].Type != DataType.Table || args[0].Table != table) throw new ScriptRuntimeException("Expected inventory receiver.");
                    if (mutation) Horizen.Networking.NetworkAuthority.RequireScriptMutation(record.Entity);
                    Check(mutation);
                    return action(args);
                });
            }
            Method("editItemRecipe", 2, 2, a => EditItemRecipe(a[1], Table(a[2])));
            Method("applyAttachmentRecipe", 2, 2, a => ApplyAttachmentRecipe(a[1], Table(a[2])));
            Method("createInstance", 1, 1, a => CreateInstance(Table(a[1])), true);
            Method("getInstances", 0, 0, a => Instances());
            Method("getInstance", 1, 1, a => ItemSnapshot(Instance(a[1])));
            Method("exportInstance", 1, 2, a => ExportItemRecipe(Instance(a[1]), a.Count == 3 && Boolean(a[2])));
            Method("captureInstance", 1, 1, a => CaptureState(Instance(a[1])));
            Method("restoreInstance", 2, 2, a => { RequireRecipeMutation(); RestoreState(Instance(a[1]), a[2]); return DynValue.True; }, true);
            Method("removeInstance", 1, 1, a => { var item = Instance(a[1]); DetachInstance(item, CaptureState(item)); return DynValue.True; }, true);
            Method("transferInstanceTo", 2, 2, a => TransferInstance(resolveInventory(a[1]), Instance(a[2])), true);
            Method("equipInstance", 1, 3, a => Bool(EquipInstance(Instance(a[1]), a.Count >= 3 ? Group(a[2]) : 0, a.Count == 4 && Boolean(a[3]))), true);
            Method("exportDefinitionRecipe", 1, 1, a => DefinitionRecipe(Resolve(a[1])));
            Method("importDefinitionRecipe", 1, 1, a => { RequireRecipeMutation(); return Definition(ValidateDefinitionRecipe(Table(LuaDataCodec.Copy(script, a[1])), true)); }, true);
            Method("makeItemRecipe", 1, 1, a => MakeItemRecipe(Table(a[1])));
            Method("validateItemRecipe", 1, 1, a => { ReadItemRecipe(a[1]); return DynValue.True; });
            Method("createItemRecipe", 1, 1, a => CreateItemRecipe(a[1]), true);
            Method("exportItemRecipe", 2, 3, a => ExportItemRecipe(RecipeItem(a[1], a[2]), a.Count == 4 && Boolean(a[3])));
            Method("captureItemState", 2, 2, a => CaptureState(RecipeItem(a[1], a[2])));
            Method("restoreItemState", 3, 3, a => { RequireRecipeMutation(); RestoreState(RecipeItem(a[1], a[2]), a[3]); return DynValue.True; }, true);
            Method("transferRecipeTo", 3, 3, a => TransferRecipe(resolveInventory(a[1]), RecipeItem(a[2], a[3])), true);
        }
    }
}
