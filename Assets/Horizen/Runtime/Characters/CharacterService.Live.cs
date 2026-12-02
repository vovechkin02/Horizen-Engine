using System;
using System.Linq;
using Horizen.Characters.Construction;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Networking;
using Horizen.Persistence;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters
{
    public sealed partial class CharacterService
    {
        internal Action<GameObject> BeforeLocalControllerChange;

        /// <summary>Changes the logical AI/Lua role in place; the underlying native AI structure is identical.</summary>
        internal void SetControllerMode(Record record, string mode)
        {
            RequireSource(record);
            NetworkAuthority.RequireScriptMutation(record.Entity);
            ExecutionPolicy.RequireGlobalMutation("Character.setControllerMode");
            if (!record.Entity.Owned || record.Definition == null || record.Controller == "player" || (mode != "ai" && mode != "lua"))
                throw new InvalidOperationException("In-place control mode is supported only for generated AI/Lua actors. Use convertControllerLive for player structure changes.");
            record.Control.CheckMutation();
            if (record.Controller == mode) return;
            if (!record.Locomotion.Alive || record.Control.Abilities().Any(value => value.IsActive && !(value is Control.ScriptMovementAbility) && !(value is Opsive.UltimateCharacterController.Character.Abilities.AI.NavMeshAgentMovement)) || record.Control.Effects().Any(value => value.IsActive))
                throw new InvalidOperationException("Stop unrelated active capabilities before changing controller mode.");
            BeforeLocalControllerChange?.Invoke(record.Entity.Object);
            record.Control.Stop();
            if (record.Control.Abilities().Any(value => value.IsActive)) throw new InvalidOperationException("Native movement did not stop; controller mode unchanged.");
            record.Controller = mode;
            record.Definition.controller = mode;
        }

        /// <summary>Captures an independent idle snapshot using the actual current recipe and native state.</summary>
        internal DynValue CaptureLive(Record source, DynValue selection)
        {
            RequireSource(source);
            ExecutionPolicy.RequireMutation(source.Entity.Scope);
            return CharacterLiveState.Capture(script, source, ExportRecipe(source, selection));
        }

        internal DynValue ValidateLive(DynValue value)
        {
            CharacterLiveState.Parse(script, value);
            return DynValue.True;
        }

        internal LuaOperation CloneLive(Record source, DynValue options, ResourceScope owner)
        {
            var snapshot = CaptureLive(source, DynValue.Nil);
            return RestoreLive(snapshot, options, owner);
        }

        internal LuaOperation RebuildLive(Record source, DynValue recipe, DynValue options, ResourceScope owner)
        {
            var snapshot = CaptureLive(source, DynValue.Nil);
            return RestoreCandidate(snapshot, recipe, options, owner, true);
        }

        internal LuaOperation ConvertControllerLive(Record source, Table options, ResourceScope owner)
        {
            if (!options.Get("active").IsNil() && !Boolean(options.Get("active"))) throw new ArgumentException("Live controller conversion requires an active candidate.");
            var snapshot = CaptureLive(source, options.Get("selection"));
            var recipe = ControllerRecipe(source, options);
            var policy = new Table(script);
            policy.Set("capabilities", DynValue.NewString("matching"));
            return RestoreCandidate(snapshot, recipe, DynValue.NewTable(policy), owner, true);
        }

        internal LuaOperation RestoreLive(DynValue input, DynValue options, ResourceScope owner, bool publish = true) => RestoreCandidate(input, DynValue.Nil, options, owner, false, publish);

        /// <summary>Builds a new candidate and applies portable state before its single creation notification.</summary>
        private LuaOperation RestoreCandidate(DynValue input, DynValue replacement, DynValue policy, ResourceScope owner, bool structural, bool publish = true)
        {
            RequireOfflineRecipe();
            var snapshot = CharacterLiveState.Parse(script, input);
            var recipe = Table(LuaDataCodec.Copy(script, replacement.IsNil() ? snapshot.Get("recipe") : replacement));
            var options = policy.IsNil() ? new Table(script) : Table(policy);
            CharacterReconfiguration.Keys(options, "id", "name", "position", "rotation", "capabilities", "preserveInventory", "preserveAttributes", "preserveModel");
            var capabilities = options.Get("capabilities").IsNil() ? "exact" : String(options.Get("capabilities"));
            if (capabilities != "exact" && (!structural || capabilities != "matching" && capabilities != "reset")) throw new ArgumentException("Expected exact capability preservation, or an explicit structural matching/reset policy.");
            bool Preserve(string key)
            {
                var value = options.Get(key);
                if (value.IsNil()) return true;
                var preserve = Boolean(value);
                if (!preserve && !structural) throw new ArgumentException("State can only be dropped during explicit structural rebuild.");
                return preserve;
            }
            var inventory = Preserve("preserveInventory"); var attributes = Preserve("preserveAttributes"); var model = Preserve("preserveModel");
            var sourceSpawn = snapshot.Get("recipe").Table.Get("spawn").Table;
            var spawn = recipe.Get("spawn").IsNil() ? new Table(script) : Table(recipe.Get("spawn"));
            foreach (var key in new[] { "name", "position", "rotation" })
            {
                if (!options.Get(key).IsNil()) spawn.Set(key, options.Get(key));
                else if (spawn.Get(key).IsNil()) spawn.Set(key, sourceSpawn.Get(key));
            }
            if (!options.Get("id").IsNil()) spawn.Set("id", options.Get("id"));
            spawn.Set("active", DynValue.True);
            recipe.Set("spawn", DynValue.NewTable(spawn));
            var parsed = CharacterRecipe.Parse(script, DynValue.NewTable(recipe));
            // A changed generated definition may deliberately remove inventory/health/model structure only through an explicit policy.
            if (parsed.Definition != null && inventory && parsed.Definition.inventory != !snapshot.Get("items").IsNil()) throw new ArgumentException("Target inventory layout differs. Specify preserveInventory=false to reset inventory during structural rebuild.");
            if (parsed.Definition != null && attributes && parsed.Definition.health != !snapshot.Get("health").IsNil()) throw new ArgumentException("Target health layout differs. Specify preserveAttributes=false to reset attributes during structural rebuild.");
            owner = entities.CreationScope(owner);
            ExecutionPolicy.RequireAllocation(owner);
            var creation = CreateRecipe(DynValue.NewTable(recipe), owner, publish: false);
            Record candidate = null;
            LuaOperation item = null, outer = null;
            var index = 1;
            var applied = false;
            var committed = false;
            var deadline = scheduler.RealTime + 60;
            try
            {
                outer = scheduler.CreateOperation(owner, operation =>
                {
                    RequireOfflineRecipe();
                    if (scheduler.RealTime >= deadline) throw new InvalidOperationException("Live character reconstruction timed out.");
                    if (!Ready(creation)) return;
                    candidate ??= Resolve(creation.Result);
                    if (!candidate.Alive || !candidate.PendingRecipe || !candidate.Entity.PendingPublication) throw new InvalidOperationException("Candidate is no longer available.");
                    if (!candidate.Control.MutationReady) return;
                    if (!applied)
                    {
                        if (candidate.Control.Abilities().Any(value => value.IsActive) || candidate.Control.Effects().Any(value => value.IsActive)) return;
                        CharacterLiveState.Apply(candidate, snapshot, capabilities, attributes, model);
                        applied = true;
                    }
                    if (inventory && !snapshot.Get("items").IsNil())
                    {
                        if (!candidate.Inventory.Available) return;
                        var items = Table(snapshot.Get("items"));
                        if (item != null) { if (!Ready(item)) return; item = null; index++; }
                        if (index <= items.Length) { item = scheduler.Resolve(candidate.Inventory.BuildNetworkItem(items.Get(index), null)); return; }
                        candidate.Inventory.RestoreArchiveStacks(Table(snapshot.Get("stacks")));
                        candidate.Inventory.RestoreArchiveEquipment(snapshot);
                    }
                    else if (inventory && candidate.Inventory.Available) throw new InvalidOperationException("Native inventory layout differs from snapshot.");
                    if (attributes) WorldArchiveService.RestoreAttributes(candidate.Locomotion, Table(snapshot.Get("attributes")));
                    var root = candidate.Entity.Object;
                    candidate.Locomotion.SetPositionAndRotation(parsed.Spawn.Position ?? root.transform.position, parsed.Spawn.Rotation ?? root.transform.rotation);
                    operation.RequireCommit();
                    if (publish)
                    {
                        entities.Events.Emit("global:character.created", candidate.Entity.Handle);
                        candidate.PendingRecipe = false;
                        candidate.Entity.PendingPublication = false;
                    }
                    committed = true;
                    operation.Complete(candidate.Entity.Handle);
                }, Cleanup);
                return outer;
            }
            catch { Cleanup(); throw; }

            void Cleanup()
            {
                if (item != null && !item.IsDone) item.Dispose();
                if (!creation.IsDone) creation.Dispose();
                if (committed && outer?.Error == null) return;
                if (candidate == null && creation.IsDone && creation.Error == null && !creation.Result.IsNil())
                {
                    try { candidate = Resolve(creation.Result, false); }
                    catch (ScriptRuntimeException) { return; }
                }
                if (candidate != null && candidate.Entity.Alive) entities.RequestDestroy(candidate.Entity);
            }
        }

        /// <summary>Edits a detached recipe without touching live native instances. Explicit replacements are validated before construction.</summary>
        internal DynValue EditRecipe(DynValue input, Table patch)
        {
            var source = CharacterRecipe.Parse(script, input);
            CharacterReconfiguration.Keys(patch, "definition", "spawn", "configuration", "nativeAbilities", "nativeEffects", "nativeMovementTypes", "customAbilities", "customEffects", "customMovementTypes", "activeMovement", "installOrder", "clear");
            var result = source.Data;
            var clear = patch.Get("clear");
            var installChanged = false;
            bool Addition(string name) => name == "nativeAbilities" || name == "nativeEffects" || name == "nativeMovementTypes" || name == "customAbilities" || name == "customEffects" || name == "customMovementTypes";
            if (!clear.IsNil())
            {
                var list = Table(clear); WorldArchiveService.Dense(list, 10);
                foreach (var pair in list.Pairs)
                {
                    var key = String(pair.Value);
                    if (!Addition(key) && key != "configuration" && key != "activeMovement" && key != "installOrder" && key != "spawn") throw new ArgumentException("Cannot clear recipe source or schema.");
                    if (!patch.Get(key).IsNil()) throw new ArgumentException("Cannot clear and replace the same recipe field.");
                    result.Set(key, DynValue.Nil); installChanged |= Addition(key);
                }
            }
            foreach (var pair in patch.Pairs)
            {
                var key = String(pair.Key);
                if (key == "clear") continue;
                if (key == "definition")
                {
                    if (source.Definition == null) throw new ArgumentException("An authored prefab cannot be converted into a generated definition implicitly.");
                    var definitionOptions = Table(pair.Value);
                    CharacterReconfiguration.Keys(definitionOptions, "id", "name", "controller", "perspective", "startingPerspective", "firstPersonMovementType", "thirdPersonMovementType", "model", "animator", "input", "colliderMaterial", "invisibleMaterial", "movingPreset", "moveTowardsPreset", "itemCollection", "itemSetRule", "active", "health", "standardAbilities", "inventory", "ik", "footEffects", "navigation", "firstPersonItems", "position", "rotation", "components", "ragdoll", "models", "slots", "arms", "shieldAttribute", "attributes");
                    var definition = CharacterBindings.Parse(definitionOptions);
                    result.Set(key, CharacterRecipe.Make(script, definition).Table.Get("definition"));
                }
                else result.Set(key, LuaDataCodec.Copy(script, pair.Value));
                installChanged |= Addition(key);
            }
            // Changing a group requires an explicit new order or deterministic group order, never stale references.
            if (installChanged && patch.Get("installOrder").IsNil()) result.Set("installOrder", DynValue.Nil);
            CharacterRecipe.Parse(script, DynValue.NewTable(result));
            return LuaDataCodec.Copy(script, DynValue.NewTable(result));
        }

        /// <summary>Exports a scene-attached character against an explicitly supplied authored prefab source, without inferring asset addresses.</summary>
        internal DynValue ExportAuthored(Record record, string address, DynValue selection)
        {
            RequireSource(record);
            if (record.Definition != null || record.PrefabAddress != null) throw new InvalidOperationException("Use exportRecipe for a known construction source.");
            var result = CharacterRecipe.MakePrefab(script, address).Table;
            var spawn = new Table(script); var root = record.Entity.Object;
            spawn.Set("name", DynValue.NewString(root.name)); spawn.Set("position", Vector(script, root.transform.position)); spawn.Set("rotation", Rotation(script, root.transform.rotation)); spawn.Set("active", DynValue.NewBoolean(root.activeSelf));
            result.Set("spawn", DynValue.NewTable(spawn));
            result.Set("configuration", selection.IsNil() ? record.Control.CaptureConfiguredProperties() : CharacterRecipe.Capture(script, record, Table(selection)));
            record.Control.ExportAdditions(result);
            CharacterRecipe.Parse(script, DynValue.NewTable(result));
            return LuaDataCodec.Copy(script, DynValue.NewTable(result));
        }
    }
}
