using System;
using System.Collections.Generic;
using System.Linq;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Character.Abilities;
using Opsive.UltimateCharacterController.Character.Abilities.Items;
using Opsive.UltimateCharacterController.Character.Effects;
using Opsive.UltimateCharacterController.Character.MovementTypes;

namespace Horizen.Characters.Control
{
    /// <summary>Explicit catalog of supported native types. Lua never supplies arbitrary CLR type names.</summary>
    internal static class CharacterTypeRegistry
    {
        private const string Prefix = "Opsive.UltimateCharacterController.";
        private static readonly Dictionary<string, string> Abilities = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> Effects = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> Movement = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> RuntimeAddable = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Jump", "Fall", "SpeedChange", "HeightChange", "Generic", "Idle", "QuickStart", "QuickStop", "QuickTurn",
            "RestrictPosition", "RestrictRotation", "Slide", "AlignToGround", "AlignToGravityZone", "LookAt", "RotateTowards",
            "StopMovementAnimation", "AssistAim", "Interact", "Pickup", "DamageVisualization", "ImpactKnockBack",
            "Aim", "Use", "Reload", "Block", "Drop", "EquipNext", "EquipPrevious", "EquipScroll", "EquipSwitcher", "EquipUnequip",
            "ToggleEquip", "InAirMeleeUse", "MeleeCounterAttack", "Lean", "Balance", "Crawl", "Dodge", "Hang", "LedgeStrafe", "Roll", "Vault",
            "FreeClimb", "LadderClimb", "ShortClimb", "TraversalClimb", "NavMeshAgentMovement"
        };

        static CharacterTypeRegistry()
        {
            Add(Abilities, "Character.Abilities.", "AlignToGravityZone AlignToGround AssistAim DamageVisualization Die Drive Fall Generic HeightChange Idle ImpactKnockBack Interact ItemEquipVerifier Jump LookAt MoveTowards MoveWithObject Pickup QuickStart QuickStop QuickTurn Ragdoll RestrictPosition RestrictRotation Revive Ride Rideable RotateTowards Slide SpeedChange StopMovementAnimation TargetOrbit");
            Add(Abilities, "Character.Abilities.Items.", "Aim Block Drop EquipNext EquipPrevious EquipScroll EquipSwitcher EquipUnequip InAirMeleeUse MeleeCounterAttack Reload ToggleEquip Use");
            Add(Abilities, "Character.Abilities.AI.", "NavMeshAgentMovement");
            Add(Abilities, "FirstPersonController.Character.Abilities.", "Lean");
            Add(Abilities, "AddOns.Agility.", "Balance Crawl Dodge Hang LedgeStrafe Roll Vault");
            Add(Abilities, "AddOns.Climbing.", "Climb FreeClimb LadderClimb ShortClimb TraversalClimb");
            Add(Effects, "Character.Effects.", "BossStomp PlayAudioClip Shake");
            Movement.Add("firstPersonCombat", Prefix + "FirstPersonController.Character.MovementTypes.Combat");
            Movement.Add("firstPersonFreeLook", Prefix + "FirstPersonController.Character.MovementTypes.FreeLook");
            Movement.Add("thirdPersonAdventure", Prefix + "ThirdPersonController.Character.MovementTypes.Adventure");
            Movement.Add("thirdPersonCombat", Prefix + "ThirdPersonController.Character.MovementTypes.Combat");
            Movement.Add("thirdPersonTopDown", Prefix + "ThirdPersonController.Character.MovementTypes.TopDown");
            Movement.Add("thirdPersonPseudo3D", Prefix + "ThirdPersonController.Character.MovementTypes.Pseudo3D");
        }

        private static void Add(Dictionary<string, string> map, string ns, string names)
        {
            foreach (var name in names.Split(' ')) map.Add(name, Prefix + ns + name);
        }

        internal static string Alias(string name)
        {
            if (name.Equals("sprint", StringComparison.OrdinalIgnoreCase)) return "SpeedChange";
            if (name.Equals("crouch", StringComparison.OrdinalIgnoreCase)) return "HeightChange";
            if (name.Equals("navigation", StringComparison.OrdinalIgnoreCase)) return "NavMeshAgentMovement";
            return name;
        }

        private static Type Find(string fullName)
        {
            var core = typeof(UltimateCharacterLocomotion).Assembly.GetType(fullName, false);
            if (core != null) return core;
            // Only fixed, repository-owned add-on namespaces in the known add-on assembly.
            foreach (var assembly in UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies())
                if (assembly.GetName().Name == "Opsive.UltimateCharacterController.AddOns")
                    return assembly.GetType(fullName, false);
            return Type.GetType(fullName + ", Opsive.UltimateCharacterController.AddOns", false);
        }

        private static Dictionary<string, string> Map(string kind) => kind switch
        {
            "ability" => Abilities, "effect" => Effects, "movementType" => Movement,
            _ => throw new ArgumentException("Unknown character type category: " + kind)
        };

        private static Type Base(string kind) => kind switch
        {
            "ability" => typeof(Ability), "effect" => typeof(Effect), "movementType" => typeof(MovementType),
            _ => throw new ArgumentException("Unknown character type category: " + kind)
        };

        internal static Type Resolve(string kind, string name)
        {
            if (kind == "ability") name = Alias(name);
            if (kind == "effect" && name.Equals("BossStomp", StringComparison.OrdinalIgnoreCase)) return typeof(RuntimeBossStomp);
            if (kind == "effect" && name.Equals("PlayAudioClip", StringComparison.OrdinalIgnoreCase)) return typeof(RuntimeAudioClipEffect);
            if (!Map(kind).TryGetValue(name, out var fullName)) throw new ArgumentException("Unknown " + kind + ": " + name);
            var type = Find(fullName);
            if (type == null || type.IsAbstract || !Base(kind).IsAssignableFrom(type) || type.GetConstructor(Type.EmptyTypes) == null)
                throw new InvalidOperationException("Native " + kind + " is not installed: " + name);
            return type;
        }

        internal static bool CanAdd(Type type)
        {
            return RuntimeAddable.Contains(type.Name) && type != typeof(MoveTowards) && type != typeof(ItemEquipVerifier);
        }

        internal static IEnumerable<(string Name, Type Type)> Available(string kind)
        {
            foreach (var pair in Map(kind).OrderBy(entry => entry.Key, StringComparer.Ordinal))
            {
                var type = kind == "effect" && pair.Key == "BossStomp" ? typeof(RuntimeBossStomp) : kind == "effect" && pair.Key == "PlayAudioClip" ? typeof(RuntimeAudioClipEffect) : Find(pair.Value);
                if (type != null && !type.IsAbstract && Base(kind).IsAssignableFrom(type) && type.GetConstructor(Type.EmptyTypes) != null)
                    yield return (pair.Key, type);
            }
        }

        internal static string Name(object value)
        {
            var type = value.GetType();
            if (value is LuaAbility ability && ability.Definition != null) return ability.Definition.Name;
            if (value is LuaEffect effect && effect.Definition != null) return effect.Definition.Name;
            if (value is LuaMovementType movement && movement.Definition != null) return movement.Definition.Name;
            if (value is RuntimeBossStomp) return "BossStomp";
            if (value is RuntimeAudioClipEffect) return "PlayAudioClip";
            foreach (var pair in Movement) if (pair.Value == type.FullName) return pair.Key;
            return type.Name;
        }
    }
}
