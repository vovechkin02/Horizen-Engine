using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Horizen.Characters.Control;
using Horizen.Networking;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character.Abilities;
using Opsive.UltimateCharacterController.Character.Effects;
using Opsive.UltimateCharacterController.Character.MovementTypes;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters.Construction
{
    /// <summary>Applies validated in-place configuration to an existing character without recreating native systems.</summary>
    internal static class CharacterReconfiguration
    {
        private sealed class Change
        {
            internal object Owner;
            internal PropertyInfo Property;
            internal object Previous;
            internal object Next;
        }

        internal static void Apply(CharacterService.Record record, Table options, Horizen.Networking.Characters.ServerRecipePermit permit = null)
        {
            record.Control.CheckMutation();
            Horizen.Lifetimes.ExecutionPolicy.RequireOwnership(record.Entity.Scope);
            if (permit != null) permit.Require(record);
            else
            {
                NetworkAuthority.RequireScriptMutation(record.Entity);
                if (NetworkAuthority.SessionActive) throw new InvalidOperationException("Character reconfiguration requires an offline world.");
            }
            if (!record.Entity.Owned) throw new InvalidOperationException("Reconfiguration requires an engine-owned character.");
            Keys(options, "name", "position", "rotation", "locomotion", "abilities", "effects", "movementTypes");
            if (record.Control.Abilities().Any(ability => ability.IsActive) || record.Control.Effects().Any(effect => effect.IsActive)) throw new InvalidOperationException("Stop active abilities and effects before reconfiguring.");
            var changes = new List<Change>();
            var seen = new HashSet<(object, string)>();
            void Prepare(object owner, DynValue properties)
            {
                foreach (var entry in CharacterProperties.Prepare(owner.GetType(), properties))
                {
                    // These setters can register native callbacks, change state or start/stop simulation.
                    if (!IsPortableProperty(entry.Property.Name))
                        throw new ArgumentException("Use the explicit native lifecycle API for " + entry.Property.Name + ".");
                    if (changes.Count >= 256 || !seen.Add((owner, entry.Property.Name))) throw new ArgumentException("Duplicate or excessive reconfiguration properties.");
                    var previous = entry.Property.GetValue(owner);
                    // Native animation trigger setters copy the input into the current instance.
                    if (previous is Opsive.UltimateCharacterController.Utility.AnimationEventTrigger trigger)
                        previous = new Opsive.UltimateCharacterController.Utility.AnimationEventTrigger(trigger.WaitForAnimationEvent, trigger.Duration);
                    changes.Add(new Change { Owner = owner, Property = entry.Property, Previous = previous, Next = entry.Value });
                }
            }
            void Group(string key, Func<string, int, object> find)
            {
                var value = options.Get(key);
                if (value.IsNil()) return;
                var entries = Table(value);
                if (entries.MetaTable != null || entries.Length > 128 || entries.Pairs.Count() != entries.Length) throw new ArgumentException("Expected a contiguous configuration list.");
                for (var i = 1; i <= entries.Length; i++)
                {
                    var entry = Table(entries.Get(i)); Keys(entry, "type", "occurrence", "properties");
                    var occurrence = entry.Get("occurrence").IsNil() ? 1 : Number(entry.Get("occurrence"));
                    if (occurrence < 1 || occurrence > 128 || Math.Truncate(occurrence) != occurrence) throw new ArgumentException("Invalid occurrence.");
                    var owner = find(String(entry.Get("type")), (int)occurrence) ?? throw new ArgumentException("Native configuration target is not installed.");
                    if (owner is ScriptMovementAbility || CharacterControl.CustomDefinition(owner) != null) throw new ArgumentException("Use the scripted movement API.");
                    Prepare(owner, entry.Get("properties"));
                }
            }
            Prepare(record.Locomotion, options.Get("locomotion"));
            Group("abilities", (name, occurrence) => record.Control.FindAbility(name, occurrence));
            Group("effects", (name, occurrence) => record.Control.FindEffect(name, occurrence));
            Group("movementTypes", (name, occurrence) => occurrence == 1 ? record.Control.FindMovement(name) : null);
            var root = record.Entity.Object;
            var nameValue = options.Get("name");
            var newName = nameValue.IsNil() ? root.name : String(nameValue);
            var position = options.Get("position").IsNil() ? root.transform.position : Vector(options.Get("position"));
            var rotation = options.Get("rotation").IsNil() ? root.transform.rotation : Rotation(options.Get("rotation"));
            var move = !options.Get("position").IsNil() || !options.Get("rotation").IsNil();
            var previousName = root.name;
            var previousPosition = root.transform.position;
            var previousRotation = root.transform.rotation;
            var attempted = 0;
            try
            {
                foreach (var change in changes)
                {
                    attempted++;
                    change.Property.SetValue(change.Owner, change.Next);
                }
                root.name = newName;
                if (move) record.Locomotion.SetPositionAndRotation(position, rotation);
                foreach (var change in changes) record.Control.RecordProperty(change.Owner, change.Property.Name);
            }
            catch (Exception exception)
            {
                var failures = new List<Exception> { exception };
                for (var i = attempted - 1; i >= 0; i--)
                {
                    var change = changes[i];
                    try { change.Property.SetValue(change.Owner, change.Previous); }
                    catch (Exception failure) { failures.Add(failure); }
                }
                root.name = previousName;
                if (move) try { record.Locomotion.SetPositionAndRotation(previousPosition, previousRotation); } catch (Exception failure) { failures.Add(failure); }
                throw new AggregateException("Character reconfiguration failed; rollback attempted.", failures);
            }
        }

        private static readonly HashSet<string> LifecycleProperties = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Enabled", "StartType", "StopType", "StartWhenEnabled", "State", "TimeScale", "AbilityIndexParameter", "ItemStateIndex", "ActionID", "SlotID"
        };

        internal static bool IsPortableProperty(string name) => !LifecycleProperties.Contains(name);

        internal static void Keys(Table table, params string[] names)
        {
            if (table.MetaTable != null || table.Pairs.Any(pair => pair.Key.Type != DataType.String || !names.Contains(pair.Key.String, StringComparer.Ordinal)))
                throw new ArgumentException("Unexpected character configuration field.");
        }
    }
}
