using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Characters.Construction;
using Horizen.Characters.Control;
using Horizen.Lifetimes;
using Horizen.Networking;
using Horizen.Networking.Characters;
using Horizen.Persistence;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters
{
    public sealed partial class CharacterService
    {
        /// <summary>Reconstructs a recipe, waits for native initialization and commits its configuration.</summary>
        internal LuaOperation CreateRecipe(DynValue value, ResourceScope owner, ServerRecipePermit permit = null, bool publish = true)
        {
            if (permit == null) RequireOfflineRecipe(); else permit.Require(owner);
            var recipe = CharacterRecipe.Parse(script, value);
            if (permit != null && (recipe.Definition == null || recipe.Definition.controller == "player" || !recipe.Definition.active || recipe.Custom.Count != 0))
                throw new ArgumentException("Online simulation requires an active generated AI/Lua recipe without custom native capabilities.");
            owner = entities.CreationScope(owner);
            ExecutionPolicy.RequireAllocation(owner);
            var expectedActive = recipe.Definition != null ? (bool?)recipe.Definition.active : recipe.Spawn.Active;
            if (recipe.RequiresConfiguration)
            {
                if (recipe.Definition != null) recipe.Definition.active = true;
                else recipe.Spawn.Active = true;
            }
            var creation = recipe.Definition != null ? Create(recipe.Definition, null, owner, false, permit) : Spawn(recipe.Prefab, recipe.Spawn, owner, false);
            Record record = null;
            var committed = false;
            var deadline = -1d;
            try
            {
                return scheduler.CreateOperation(owner, operation =>
                {
                    if (permit == null) RequireOfflineRecipe(); else permit.Require(owner);
                    if (!Ready(creation)) return;
                    if (record == null)
                    {
                        record = Resolve(creation.Result);
                        permit?.Bind(record);
                    }
                    if (recipe.RequiresConfiguration)
                    {
                        if (deadline < 0) deadline = scheduler.RealTime + 10;
                        if (!record.Control.MutationReady)
                        {
                            if (scheduler.RealTime >= deadline) throw new InvalidOperationException("Character initialization timed out.");
                            return;
                        }
                        if (recipe.Configuration != null && (record.Control.Abilities().Any(item => item.IsActive) || record.Control.Effects().Any(item => item.IsActive)))
                        {
                            if (scheduler.RealTime >= deadline) throw new InvalidOperationException("Character did not become idle for configuration.");
                            return;
                        }
                        foreach (var item in recipe.Install)
                        {
                            if (item.Custom != null) record.Control.AddCustom(item.Custom);
                            else if (item.Kind == "ability") record.Control.AddAbility(item.Name, item.Properties);
                            else if (item.Kind == "effect") record.Control.AddEffect(item.Name, item.Properties);
                            else record.Control.AddMovement(item.Name);
                        }
                        if (recipe.Configuration != null) CharacterReconfiguration.Apply(record, recipe.Configuration, permit);
                        if (recipe.ActiveMovement != null)
                        {
                            var movement = record.Control.FindMovement(recipe.ActiveMovement) ?? throw new ArgumentException("Requested movement type is not installed.");
                            record.Control.SetMovement(movement);
                            if (record.Locomotion.ActiveMovementType != movement) throw new InvalidOperationException("Native movement activation failed.");
                        }
                    }
                    var active = expectedActive ?? record.PrefabDefaultActive;
                    record.Entity.Object.SetActive(active);
                    if (record.Definition != null) record.Definition.active = active;
                    record.Recipe = LuaDataCodec.Copy(script, DynValue.NewTable(recipe.Data));
                    operation.RequireCommit();
                    if (permit == null && publish)
                    {
                        entities.Events.Emit("global:character.created", record.Entity.Handle);
                        record.PendingRecipe = false;
                        record.Entity.PendingPublication = false;
                    }
                    committed = true;
                    operation.Complete(record.Entity.Handle);
                }, Cleanup);
            }
            catch { Cleanup(); throw; }

            void Cleanup()
            {
                if (!creation.IsDone) creation.Dispose();
                if (committed) return;
                if (record == null && creation.IsDone && creation.Error == null && !creation.Result.IsNil())
                {
                    // Entity teardown may already have removed the registry entry on scope cancellation.
                    try { record = Resolve(creation.Result, false); }
                    catch (ScriptRuntimeException) { return; }
                }
                if (record != null && record.Entity.Alive) entities.RequestDestroy(record.Entity);
            }
        }

        private static void RequireOfflineRecipe()
        {
            if (NetworkAuthority.SessionActive) throw new InvalidOperationException("Character recipes are offline-only until network reconstruction is implemented.");
        }

        private static void RequireSource(Record record)
        {
            RequireOfflineRecipe();
            NetworkAuthority.RequireLocalHierarchy(record.Entity.Object);
            ExecutionPolicy.RequireOwnership(record.Entity.Scope);
            if (!record.Alive || record.PendingRecipe) throw new InvalidOperationException("Expected a completed local character.");
        }

        /// <summary>Exports the construction source, currently installed portable additions and selected configuration.</summary>
        internal DynValue ExportRecipe(Record record, DynValue selection, ServerRecipePermit permit = null)
        {
            if (permit == null) RequireSource(record);
            else { permit.Require(record); if (record.PendingRecipe) throw new InvalidOperationException("Simulation is not committed."); }
            Table result;
            if (record.Definition != null)
            {
                var definition = CopyDefinition(record);
                definition.id = null;
                result = CharacterRecipe.Make(script, definition).Table;
            }
            else if (record.PrefabAddress != null) result = CharacterRecipe.MakePrefab(script, record.PrefabAddress).Table;
            else throw new InvalidOperationException("Attached scene characters have no known Addressable source. Supply a recipe explicitly.");
            var spawn = new Table(script);
            var root = record.Entity.Object;
            spawn.Set("name", DynValue.NewString(root.name));
            spawn.Set("position", Vector(script, root.transform.position));
            spawn.Set("rotation", Rotation(script, root.transform.rotation));
            spawn.Set("active", DynValue.NewBoolean(root.activeSelf));
            result.Set("spawn", DynValue.NewTable(spawn));
            if (!selection.IsNil()) result.Set("configuration", CharacterRecipe.Capture(script, record, Table(selection)));
            else result.Set("configuration", record.Control.CaptureConfiguredProperties());
            record.Control.ExportAdditions(result);
            var movement = record.Locomotion.ActiveMovementType;
            if (movement != null && (CharacterControl.CustomDefinition(movement) != null || record.Control.IsRecipeAddition(movement) || record.Definition != null && CharacterTypeRegistry.Available("movementType").Any(entry => entry.Type == movement.GetType()) && movement.FirstPersonPerspective != (record.Definition.startingPerspective == "firstPerson")))
                result.Set("activeMovement", DynValue.NewString(CharacterTypeRegistry.Name(movement)));
            return LuaDataCodec.Copy(script, DynValue.NewTable(result));
        }

        /// <summary>Builds a replacement candidate without destroying or mutating the original character.</summary>
        internal LuaOperation Rebuild(Record record, DynValue value, ResourceScope owner)
        {
            RequireSource(record);
            var data = Table(LuaDataCodec.Copy(script, value));
            var spawn = data.Get("spawn").IsNil() ? new Table(script) : Table(data.Get("spawn"));
            if (spawn.Get("name").IsNil()) spawn.Set("name", DynValue.NewString(record.Entity.Object.name));
            if (spawn.Get("position").IsNil()) spawn.Set("position", Vector(script, record.Entity.Object.transform.position));
            if (spawn.Get("rotation").IsNil()) spawn.Set("rotation", Rotation(script, record.Entity.Object.transform.rotation));
            if (spawn.Get("active").IsNil()) spawn.Set("active", DynValue.NewBoolean(record.Entity.Object.activeSelf));
            data.Set("spawn", DynValue.NewTable(spawn));
            return CreateRecipe(DynValue.NewTable(data), owner);
        }

        /// <summary>Converts generated controller structure by rebuilding through the supported native builder.</summary>
        internal LuaOperation ConvertController(Record record, Table options, ResourceScope owner) => CreateRecipe(ControllerRecipe(record, options), owner);

        private DynValue ControllerRecipe(Record record, Table options)
        {
            RequireSource(record);
            if (record.Definition == null) throw new InvalidOperationException("Controller conversion requires a generated construction definition, not an opaque prefab.");
            CharacterReconfiguration.Keys(options, "controller", "input", "navigation", "id", "name", "active", "selection");
            var data = ExportRecipe(record, options.Get("selection")).Table;
            var definition = JsonUtility.FromJson<CharacterDefinition>(data.Get("definition").String);
            definition.controller = String(options.Get("controller"));
            definition.input = options.Get("input").IsNil() ? (definition.controller == "player" ? definition.input : null) : String(options.Get("input"));
            definition.navigation = options.Get("navigation").IsNil() ? definition.controller != "player" && definition.navigation : Boolean(options.Get("navigation"));
            definition.Validate();
            data.Set("definition", DynValue.NewString(JsonUtility.ToJson(definition)));
            var spawn = Table(data.Get("spawn"));
            foreach (var key in new[] { "id", "name", "active" }) if (!options.Get(key).IsNil()) spawn.Set(key, options.Get(key));
            return DynValue.NewTable(data);
        }
    }
}
