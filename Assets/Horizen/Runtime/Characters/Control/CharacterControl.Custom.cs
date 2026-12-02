using System;
using System.Linq;
using System.Collections.Generic;
using Horizen.Persistence;
using Horizen.Characters.Construction;
using static Horizen.Entities.LuaValues;
using MoonSharp.Interpreter;
using Horizen.Lifetimes;
using Horizen.Networking;
using Opsive.UltimateCharacterController.Character.Abilities;
using Opsive.UltimateCharacterController.Character.Effects;
using Opsive.UltimateCharacterController.Character.MovementTypes;
using UnityEngine;

namespace Horizen.Characters.Control
{
    internal sealed partial class CharacterControl
    {
        private readonly Dictionary<object, (string Group, string Name, DynValue Properties)> recipeAdditions =
            new Dictionary<object, (string, string, DynValue)>();

        private readonly Dictionary<object, HashSet<string>> configuredProperties = new Dictionary<object, HashSet<string>>();

        /// <summary>Tracks successful portable edits by native instance, not by a mutable ability index.</summary>
        internal void RecordProperty(object native, string name)
        {
            if (!CharacterReconfiguration.IsPortableProperty(name)) return;
            if (!configuredProperties.TryGetValue(native, out var names)) configuredProperties.Add(native, names = new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            names.Add(name);
        }

        internal void SetRecipeProperty(object native, string name, DynValue value)
        {
            var options = new Table(script); options.Set(name, value);
            var changes = CharacterProperties.Prepare(native.GetType(), DynValue.NewTable(options));
            CharacterProperties.Apply(native, changes);
            foreach (var change in changes) RecordProperty(native, change.Property.Name);
        }

        /// <summary>Refreshes edits from the live native objects and resolves their current occurrence after reorder/removal.</summary>
        internal DynValue CaptureConfiguredProperties()
        {
            var selection = new Table(script);
            DynValue Names(object native)
            {
                if (!configuredProperties.TryGetValue(native, out var names) || names.Count == 0) return DynValue.Nil;
                var keys = new Table(script);
                foreach (var name in names.OrderBy(value => value, StringComparer.Ordinal)) keys.Set(keys.Length + 1, DynValue.NewString(name));
                return DynValue.NewTable(keys);
            }
            selection.Set("locomotion", Names(Native));
            void Group(string name, IEnumerable<object> values)
            {
                var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var rows = new Table(script);
                foreach (var native in values)
                {
                    if (native is ScriptMovementAbility) continue;
                    var type = CharacterTypeRegistry.Name(native);
                    counts.TryGetValue(type, out var occurrence); counts[type] = ++occurrence;
                    var keys = Names(native);
                    if (keys.IsNil()) continue;
                    var row = new Table(script); row.Set("type", DynValue.NewString(type)); row.Set("occurrence", DynValue.NewNumber(occurrence)); row.Set("properties", keys);
                    rows.Set(rows.Length + 1, DynValue.NewTable(row));
                }
                if (rows.Length != 0) selection.Set(name, DynValue.NewTable(rows));
            }
            Group("abilities", Abilities()); Group("effects", Effects()); Group("movementTypes", MovementTypes());
            foreach (var native in configuredProperties.Keys.Where(value => !ReferenceEquals(value, Native) && !Contains(value)).ToArray()) configuredProperties.Remove(native);
            return selection.Pairs.Any() ? CharacterRecipe.Capture(script, record, selection) : DynValue.Nil;
        }

        internal bool HasUnportableAudio => Effects().Any(value => value is RuntimeAudioClipEffect && !IsRecipeAddition(value)) || editedAudio.Any(value => Contains(value));
        private readonly HashSet<Ability> editedAudio = new HashSet<Ability>();
        internal void RecordAudioEdit(Ability ability) => editedAudio.Add(ability);

        private DynValue CopyAdditionOptions(DynValue options) => LuaDataCodec.Copy(script, options);

        internal bool IsRecipeAddition(object value) => recipeAdditions.ContainsKey(value);

        /// <summary>Exports installed portable additions in native order, including interleaved custom and native capabilities.</summary>
        internal void ExportAdditions(Table result)
        {
            var lists = new Dictionary<string, Table>(StringComparer.Ordinal);
            var order = new Table(script);
            foreach (var item in Abilities().Cast<object>().Concat(Effects()).Concat(MovementTypes()))
            {
                string group;
                Table row;
                var custom = CustomDefinition(item);
                if (custom != null)
                {
                    group = custom.Kind == "ability" ? "customAbilities" : custom.Kind == "effect" ? "customEffects" : "customMovementTypes";
                    row = custom.ToLua(script).Table;
                }
                else if (recipeAdditions.TryGetValue(item, out var entry))
                {
                    group = entry.Group;
                    row = new Table(script); row.Set("type", DynValue.NewString(entry.Name));
                    if (!entry.Properties.IsNil())
                    {
                        var current = new Table(script);
                        foreach (var property in entry.Properties.Table.Pairs)
                        {
                            var key = String(property.Key);
                            // Lifecycle properties retain their installation values. Live enablement is a separate checkpoint field.
                            var value = CharacterReconfiguration.IsPortableProperty(key) ? CharacterProperties.Get(script, item, key) : property.Value;
                            if (value.IsNil()) throw new InvalidOperationException("Installed recipe property no longer has a portable value: " + key);
                            current.Set(key, value);
                        }
                        CharacterProperties.Prepare(item.GetType(), DynValue.NewTable(current));
                        row.Set("properties", DynValue.NewTable(current));
                    }
                }
                else continue;
                if (!lists.TryGetValue(group, out var list)) lists.Add(group, list = new Table(script));
                if (list.Length >= 32) throw new InvalidOperationException("Recipe addition capacity exceeded.");
                var index = list.Length + 1;
                list.Set(index, DynValue.NewTable(row));
                var position = new Table(script); position.Set("group", DynValue.NewString(group)); position.Set("index", DynValue.NewNumber(index));
                order.Set(order.Length + 1, DynValue.NewTable(position));
            }
            foreach (var entry in lists) result.Set(entry.Key, DynValue.NewTable(entry.Value));
            if (order.Length != 0) result.Set("installOrder", DynValue.NewTable(order));
        }

        internal static LuaCapabilityDefinition CustomDefinition(object value) => value switch
        {
            LuaAbility ability => ability.Definition,
            LuaEffect effect => effect.Definition,
            LuaMovementType movementType => movementType.Definition,
            _ => null
        };

        /// <summary>Installs a named native capability only on an initialized, owned offline character.</summary>
        internal object AddCustom(LuaCapabilityDefinition definition)
        {
            CheckMutation();
            ExecutionPolicy.RequireAllocation(record.Entity.Scope);
            NetworkAuthority.RequireLocalHierarchy(record.Entity.Object);
            if (!record.Entity.Owned || NetworkAuthority.SessionActive) throw new InvalidOperationException("Custom capabilities require an owned offline character.");
            if (Abilities().Cast<object>().Concat(Effects()).Concat(MovementTypes()).Any(value => string.Equals(CharacterTypeRegistry.Name(value), definition.Name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Custom capability name already installed.");
            switch (definition.Kind)
            {
                case "ability":
                    if (Abilities().Length >= 128) throw new InvalidOperationException("Ability capacity exceeded.");
                    var ability = new LuaAbility(); ability.Configure(definition);
                    var previousAbilities = Native.Abilities ?? Array.Empty<Ability>();
                    try
                    {
                        Native.Abilities = previousAbilities.Concat(new Ability[] { ability }).ToArray();
                        ability.Start(); addedAbilities.Add(ability); return ability;
                    }
                    catch
                    {
                        if (Contains(ability)) { ability.OnDestroy(); Native.Abilities = previousAbilities; }
                        throw;
                    }
                case "effect":
                    if (Effects().Length >= 64) throw new InvalidOperationException("Effect capacity exceeded.");
                    var effect = new LuaEffect { Definition = definition };
                    var previousEffects = Native.Effects ?? Array.Empty<Effect>();
                    try
                    {
                        Native.Effects = previousEffects.Concat(new Effect[] { effect }).ToArray();
                        effect.Start(); addedEffects.Add(effect); effectState[effect] = false; return effect;
                    }
                    catch
                    {
                        if (Contains(effect)) { effect.OnDestroy(); Native.Effects = previousEffects; }
                        throw;
                    }
                case "movement":
                    if (!MovementTypes().Any(value => value.FirstPersonPerspective == definition.FirstPerson)) throw new ArgumentException("Character does not support this perspective.");
                    LuaMovementType movementType = definition.FirstPerson ? new LuaFirstPersonMovement() : new LuaThirdPersonMovement();
                    if (MovementTypes().Any(value => value.GetType() == movementType.GetType())) throw new InvalidOperationException("Only one custom native movement type per perspective is supported.");
                    movementType.Definition = definition;
                    var previousMovement = Native.MovementTypes ?? Array.Empty<MovementType>();
                    try
                    {
                        Native.MovementTypes = previousMovement.Concat(new MovementType[] { movementType }).ToArray();
                        movementType.Initialize(Native); movementType.Awake(); addedMovement.Add(movementType); return movementType;
                    }
                    catch { Native.MovementTypes = previousMovement; movementType.OnDestroy(); throw; }
                default: throw new ArgumentException("Unknown capability kind.");
            }
        }

        /// <summary>Ends timed capabilities outside native simulation traversal, including on session admission.</summary>
        private void PollCustomCapabilities()
        {
            if (addedAbilities.Count == 0 && addedEffects.Count == 0 && addedMovement.Count == 0) return;
            var unavailable = NetworkAuthority.SessionActive || NetworkAuthority.IsNetworked(record.Entity.Object);
            foreach (var ability in addedAbilities.OfType<LuaAbility>().Where(value => value.IsActive).ToArray())
                if (unavailable || ability.Definition.StopWhenConditionLost && !ability.ConditionsMet || ability.Definition.Duration > 0 && Time.time - ability.StartedAt >= ability.Definition.Duration) Native.TryStopAbility(ability, true);
            foreach (var effect in addedEffects.OfType<LuaEffect>().Where(value => value.IsActive).ToArray())
            {
                if (!unavailable && (effect.Definition.Duration == 0 || Time.time - effect.StartedAt < effect.Definition.Duration)) continue;
                NormalizeEffects(); Native.TryStopEffect(effect); NormalizeEffects();
            }
            if (unavailable && Native.ActiveMovementType is LuaMovementType active)
            {
                var fallback = MovementTypes().FirstOrDefault(value => !(value is LuaMovementType) && value.FirstPersonPerspective == active.FirstPersonPerspective);
                if (fallback != null) Native.SetMovementType(fallback.GetType());
            }
        }
    }
}
