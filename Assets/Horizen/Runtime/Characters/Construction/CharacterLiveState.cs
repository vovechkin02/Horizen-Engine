using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Characters.Control;
using Horizen.Persistence;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Character.Abilities;
using Opsive.UltimateCharacterController.Character.Effects;
using Opsive.UltimateCharacterController.Traits;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;
using NativeAttribute = Opsive.UltimateCharacterController.Traits.Attribute;

namespace Horizen.Characters.Construction
{
    /// <summary>Detached live state for a supported idle native character. A checkpoint never retains native object references.</summary>
    internal static class CharacterLiveState
    {
        internal static void RequireIdle(CharacterService.Record record)
        {
            if (!record.Entity.Owned || !record.Control.MutationReady || !record.Locomotion.Alive || record.Locomotion.Moving ||
                record.Locomotion.ActiveItemAbilityCount != 0 || record.Control.Abilities().Any(value => value.IsActive) || record.Control.Effects().Any(value => value.IsActive))
                throw new InvalidOperationException("Live character capture requires an owned, initialized, idle, living character. Stop movement, abilities and effects first.");
            if (record.Entity.Object.transform.parent != null || record.Locomotion.MovingPlatform != null)
                throw new InvalidOperationException("Live capture requires an independent root without a moving platform.");
        }

        internal static DynValue Capture(Script script, CharacterService.Record record, DynValue recipe, bool archive = false)
        {
            RequireIdle(record);
            if (record.Control.HasUnportableAudio || record.Presentation.HasUnportablePresentation)
                throw new InvalidOperationException("Runtime audio, material, attachment or animation overrides require explicit reconstruction.");
            if (!archive && record.Entity.Scripts.Any(value => !value.Removed)) throw new InvalidOperationException("Use WorldArchive for Lua component state or detach scripts before live capture.");
            var root = record.Entity.Object;
            var result = new Table(script);
            result.Set("schema", DynValue.NewNumber(1));
            result.Set("recipe", recipe);
            result.Set("scale", Vector(script, root.transform.localScale));
            result.Set("layer", DynValue.NewNumber(root.layer));
            result.Set("mass", DynValue.NewNumber(root.GetComponent<Rigidbody>().mass));
            result.Set("attributes", WorldArchiveService.CaptureAttributes(script, record.Locomotion));
            var updates = new Table(script);
            foreach (var attribute in (root.GetComponent<AttributeManager>()?.Attributes ?? Array.Empty<NativeAttribute>()).OrderBy(value => value.Name, StringComparer.Ordinal))
            {
                var row = new Table(script);
                row.Set("name", DynValue.NewString(attribute.Name)); row.Set("mode", DynValue.NewString(attribute.AutoUpdateValueType.ToString()));
                row.Set("delay", DynValue.NewNumber(attribute.AutoUpdateStartDelay)); row.Set("interval", DynValue.NewNumber(attribute.AutoUpdateInterval)); row.Set("amount", DynValue.NewNumber(attribute.AutoUpdateAmount));
                updates.Set(updates.Length + 1, DynValue.NewTable(row));
            }
            result.Set("updates", DynValue.NewTable(updates));
            var health = root.GetComponent<Health>();
            if (health != null)
            {
                var row = new Table(script);
                row.Set("invincible", DynValue.NewBoolean(health.Invincible));
                row.Set("healthAttribute", DynValue.NewString(health.HealthAttribute?.Name ?? ""));
                row.Set("shieldAttribute", DynValue.NewString(health.ShieldAttribute?.Name ?? ""));
                if (health is CharacterHealth characterHealth)
                {
                    var fall = new Table(script);
                    fall.Set("enabled", DynValue.NewBoolean(characterHealth.ApplyFallDamage)); fall.Set("minimumHeight", DynValue.NewNumber(characterHealth.MinFallDamageHeight));
                    fall.Set("minimum", DynValue.NewNumber(characterHealth.MinFallDamage)); fall.Set("maximum", DynValue.NewNumber(characterHealth.MaxFallDamage)); fall.Set("deathHeight", DynValue.NewNumber(characterHealth.DeathHeight));
                    row.Set("fall", DynValue.NewTable(fall));
                }
                result.Set("health", DynValue.NewTable(row));
            }
            var respawner = root.GetComponent<Respawner>();
            if (respawner != null)
            {
                var row = new Table(script); row.Set("automatic", DynValue.NewBoolean(respawner.ScheduleRespawnOnDeath));
                row.Set("minimum", DynValue.NewNumber(respawner.MinRespawnTime)); row.Set("maximum", DynValue.NewNumber(respawner.MaxRespawnTime));
                result.Set("respawn", DynValue.NewTable(row));
            }
            result.Set("abilities", Roster(script, record.Control.Abilities().Where(value => !(value is ScriptMovementAbility)).Cast<object>()));
            result.Set("effects", Roster(script, record.Control.Effects()));
            result.Set("movementTypes", Roster(script, record.Control.MovementTypes()));
            var movement = record.Locomotion.ActiveMovementType;
            result.Set("movement", movement == null ? DynValue.Nil : DynValue.NewString(CharacterTypeRegistry.Name(movement)));
            var models = root.GetComponent<ModelManager>();
            if (models != null)
            {
                var list = models.AvailableModels ?? Array.Empty<GameObject>();
                var index = Array.IndexOf(list, models.ActiveModel);
                if (index < 0 || list.Length > 16 || list.Any(value => value == null)) throw new InvalidOperationException("Unsupported model roster.");
                var names = new Table(script);
                foreach (var model in list) names.Set(names.Length + 1, DynValue.NewString(model.name));
                result.Set("models", DynValue.NewTable(names)); result.Set("modelIndex", DynValue.NewNumber(index + 1));
            }
            if (record.Inventory.Available) record.Inventory.CaptureArchiveLoadout(result);
            else if (root.GetComponent<Opsive.UltimateCharacterController.Inventory.InventoryBase>() != null) throw new InvalidOperationException("Native inventory is not ready.");
            var value = DynValue.NewTable(result);
            Parse(script, value);
            return LuaDataCodec.Copy(script, value);
        }

        private static DynValue Roster(Script script, IEnumerable<object> values)
        {
            var list = new Table(script);
            foreach (var native in values)
            {
                var row = new Table(script);
                row.Set("type", DynValue.NewString(CharacterTypeRegistry.Name(native))); row.Set("nativeType", DynValue.NewString(native.GetType().FullName));
                if (native is Ability ability) row.Set("enabled", DynValue.NewBoolean(ability.Enabled));
                if (native is Effect effect) row.Set("enabled", DynValue.NewBoolean(effect.Enabled));
                list.Set(list.Length + 1, DynValue.NewTable(row));
            }
            return DynValue.NewTable(list);
        }

        internal static Table Parse(Script script, DynValue input)
        {
            var row = Table(LuaDataCodec.Copy(script, input));
            CharacterReconfiguration.Keys(row, "schema", "recipe", "scale", "layer", "mass", "attributes", "updates", "health", "respawn", "abilities", "effects", "movementTypes", "movement", "models", "modelIndex", "items", "stacks", "equipment", "itemRules");
            Int(row.Get("schema"), 1, 1);
            var recipe = CharacterRecipe.Parse(script, row.Get("recipe"));
            if (recipe.Spawn.Position == null || recipe.Spawn.Rotation == null || recipe.Spawn.Name == null) throw new ArgumentException("Live checkpoint requires explicit captured placement.");
            if (recipe.Spawn.Active == false || recipe.Definition != null && !recipe.Definition.active) throw new ArgumentException("Live checkpoint requires an active construction recipe.");
            var scale = Vector(row.Get("scale"));
            if (scale.x <= 0 || scale.y <= 0 || scale.z <= 0 || scale.sqrMagnitude > 1000000) throw new ArgumentException("Invalid character scale.");
            Int(row.Get("layer"), 0, 31); Range(row.Get("mass"), 0.001f, 100000);
            var attributes = Table(row.Get("attributes")); WorldArchiveService.ValidateAttributes(attributes);
            var updates = Table(row.Get("updates")); WorldArchiveService.Dense(updates, 32);
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in updates.Pairs)
            {
                var update = Table(entry.Value); CharacterReconfiguration.Keys(update, "name", "mode", "delay", "interval", "amount");
                if (!names.Add(String(update.Get("name"))) || !Enum.TryParse<NativeAttribute.AutoUpdateValue>(String(update.Get("mode")), false, out var mode) || !Enum.IsDefined(typeof(NativeAttribute.AutoUpdateValue), mode)) throw new ArgumentException("Invalid attribute update definition.");
                Range(update.Get("delay"), 0, 86400); Range(update.Get("interval"), 0, 86400); Range(update.Get("amount"), -86400, 86400);
                if (mode != NativeAttribute.AutoUpdateValue.None && Number(update.Get("interval")) < 0.01f) throw new ArgumentException("Invalid automatic update interval.");
            }
            if (names.Count != attributes.Length || attributes.Pairs.Any(pair => !names.Contains(String(pair.Value.Table.Get("name"))))) throw new ArgumentException("Attribute update roster mismatch.");
            if (!row.Get("health").IsNil())
            {
                var health = Table(row.Get("health")); CharacterReconfiguration.Keys(health, "invincible", "healthAttribute", "shieldAttribute", "fall");
                Boolean(health.Get("invincible"));
                var healthName = Text(health.Get("healthAttribute"), 512); var shield = Text(health.Get("shieldAttribute"), 512);
                if (!names.Contains(healthName) || shield.Length != 0 && (!names.Contains(shield) || shield == healthName)) throw new ArgumentException("Invalid health or shield mapping.");
                if (!health.Get("fall").IsNil())
                {
                    var fall = Table(health.Get("fall")); CharacterReconfiguration.Keys(fall, "enabled", "minimumHeight", "minimum", "maximum", "deathHeight"); Boolean(fall.Get("enabled"));
                    var min = Range(fall.Get("minimum"), 0, 1000000); Range(fall.Get("maximum"), min, 1000000);
                    var height = Range(fall.Get("minimumHeight"), 0, 1000000); Range(fall.Get("deathHeight"), height, 1000000);
                }
            }
            if (!row.Get("respawn").IsNil())
            {
                var respawn = Table(row.Get("respawn")); CharacterReconfiguration.Keys(respawn, "automatic", "minimum", "maximum"); Boolean(respawn.Get("automatic"));
                Range(respawn.Get("maximum"), Range(respawn.Get("minimum"), 0, 86400), 86400);
            }
            foreach (var group in new[] { "abilities", "effects", "movementTypes" })
            {
                var list = Table(row.Get(group)); WorldArchiveService.Dense(list, group == "abilities" ? 256 : 64);
                foreach (var entry in list.Pairs)
                {
                    var value = Table(entry.Value); CharacterReconfiguration.Keys(value, "type", "nativeType", "enabled");
                    String(value.Get("type")); String(value.Get("nativeType"));
                    if (group != "movementTypes") Boolean(value.Get("enabled"));
                    else if (!value.Get("enabled").IsNil()) throw new ArgumentException("Movement types have no enable flag.");
                }
            }
            if (!row.Get("movement").IsNil()) String(row.Get("movement"));
            if (!row.Get("models").IsNil())
            {
                var models = Table(row.Get("models")); WorldArchiveService.Dense(models, 16); Int(row.Get("modelIndex"), 1, models.Length);
                foreach (var pair in models.Pairs) String(pair.Value);
            }
            else if (!row.Get("modelIndex").IsNil()) throw new ArgumentException("Missing model roster.");
            WorldArchiveService.ValidateLoadout(row);
            return row;
        }

        /// <summary>Applies supported native state to an unpublished candidate only. Exact mode checks full capability order.</summary>
        internal static void Apply(CharacterService.Record record, Table snapshot, string capabilityMode, bool attributes, bool models)
        {
            var root = record.Entity.Object;
            if (!record.PendingRecipe || !record.Entity.PendingPublication) throw new InvalidOperationException("Live state can only be applied to an unpublished candidate.");
            root.layer = Int(snapshot.Get("layer"), 0, 31);
            root.transform.localScale = Vector(snapshot.Get("scale"));
            root.GetComponent<Rigidbody>().mass = Number(snapshot.Get("mass"));
            if (models)
            {
                var manager = root.GetComponent<ModelManager>(); var value = snapshot.Get("models");
                if (value.IsNil() != (manager == null)) throw new InvalidOperationException("Native model roster differs from snapshot.");
                if (manager != null)
                {
                    var list = Table(value); var native = manager.AvailableModels ?? Array.Empty<GameObject>();
                    if (native.Length != list.Length || Enumerable.Range(0, native.Length).Any(index => native[index] == null || native[index].name != String(list.Get(index + 1)))) throw new InvalidOperationException("Native model roster differs from snapshot.");
                    var selected = native[Int(snapshot.Get("modelIndex"), 1, native.Length) - 1];
                    if (manager.ActiveModel != selected) manager.ActiveModel = selected;
                }
            }
            if (attributes)
            {
                var manager = root.GetComponent<AttributeManager>(); var health = root.GetComponent<Health>(); var value = snapshot.Get("health");
                if (value.IsNil() != (health == null)) throw new InvalidOperationException("Native health layout differs from snapshot.");
                if (health != null)
                {
                    var row = Table(value);
                    if (health.HealthAttribute?.Name != row.Get("healthAttribute").String) throw new InvalidOperationException("Native health attribute differs from snapshot.");
                    var shield = row.Get("shieldAttribute").String;
                    if (shield.Length != 0 && manager?.GetAttribute(shield) == null) throw new InvalidOperationException("Missing native shield attribute.");
                    if ((health.ShieldAttribute?.Name ?? "") != shield) health.ShieldAttributeName = shield;
                    health.Invincible = Boolean(row.Get("invincible"));
                    if (row.Get("fall").IsNil() != !(health is CharacterHealth)) throw new InvalidOperationException("Native fall damage layout differs from snapshot.");
                    if (health is CharacterHealth characterHealth)
                    {
                        var fall = Table(row.Get("fall"));
                        characterHealth.ApplyFallDamage = Boolean(fall.Get("enabled")); characterHealth.MinFallDamageHeight = Number(fall.Get("minimumHeight"));
                        characterHealth.MinFallDamage = Number(fall.Get("minimum")); characterHealth.MaxFallDamage = Number(fall.Get("maximum")); characterHealth.DeathHeight = Number(fall.Get("deathHeight"));
                    }
                }
                WorldArchiveService.RestoreAttributes(record.Locomotion, Table(snapshot.Get("attributes")));
                foreach (var entry in Table(snapshot.Get("updates")).Pairs)
                {
                    var row = Table(entry.Value); var attribute = manager?.GetAttribute(String(row.Get("name"))) ?? throw new InvalidOperationException("Missing native attribute.");
                    var mode = (NativeAttribute.AutoUpdateValue)Enum.Parse(typeof(NativeAttribute.AutoUpdateValue), String(row.Get("mode")));
                    if (mode != NativeAttribute.AutoUpdateValue.None && health != null && (attribute == health.HealthAttribute || attribute == health.ShieldAttribute)) throw new InvalidOperationException("Health and shield auto-updates require game logic.");
                    attribute.AutoUpdateValueType = NativeAttribute.AutoUpdateValue.None;
                    attribute.AutoUpdateStartDelay = Number(row.Get("delay")); attribute.AutoUpdateInterval = Number(row.Get("interval")); attribute.AutoUpdateAmount = Number(row.Get("amount"));
                    attribute.AutoUpdateValueType = mode;
                }
                var respawner = root.GetComponent<Respawner>();
                if (snapshot.Get("respawn").IsNil() != (respawner == null)) throw new InvalidOperationException("Native respawner layout differs from snapshot.");
                if (respawner != null)
                {
                    var row = Table(snapshot.Get("respawn"));
                    respawner.MinRespawnTime = Number(row.Get("minimum")); respawner.MaxRespawnTime = Number(row.Get("maximum")); respawner.ScheduleRespawnOnDeath = Boolean(row.Get("automatic"));
                }
            }
            if (capabilityMode == "reset") return;
            void RestoreGroup(string name, IEnumerable<object> values)
            {
                var natives = values.ToArray(); var rows = Table(snapshot.Get(name));
                bool Matches(object native, Table row) => native.GetType().FullName == row.Get("nativeType").String && CharacterTypeRegistry.Name(native) == row.Get("type").String;
                if (capabilityMode == "exact" && (natives.Length != rows.Length || Enumerable.Range(0, natives.Length).Any(index => !Matches(natives[index], Table(rows.Get(index + 1)))))) throw new InvalidOperationException("Native capability roster differs: " + name);
                var used = new HashSet<object>();
                for (var i = 1; i <= rows.Length; i++)
                {
                    var row = Table(rows.Get(i));
                    var native = capabilityMode == "exact" ? natives[i - 1] : natives.FirstOrDefault(value => !used.Contains(value) && Matches(value, row));
                    if (native == null) continue;
                    used.Add(native);
                    if (native is Ability ability) ability.Enabled = Boolean(row.Get("enabled"));
                    if (native is Effect effect) effect.Enabled = Boolean(row.Get("enabled"));
                }
            }
            RestoreGroup("abilities", record.Control.Abilities().Where(value => !(value is ScriptMovementAbility)).Cast<object>());
            RestoreGroup("effects", record.Control.Effects()); RestoreGroup("movementTypes", record.Control.MovementTypes());
            if (!snapshot.Get("movement").IsNil())
            {
                var movement = record.Control.FindMovement(String(snapshot.Get("movement")));
                if (movement == null && capabilityMode == "exact") throw new InvalidOperationException("Missing active movement type.");
                if (movement != null) { record.Control.SetMovement(movement); if (record.Locomotion.ActiveMovementType != movement) throw new InvalidOperationException("Native movement restore failed."); }
            }
        }
    }
}
