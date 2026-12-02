using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Entities;
using Horizen.Lifetimes;
using Opsive.Shared.Audio;
using MoonSharp.Interpreter;
using Opsive.Shared.StateSystem;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Character.Abilities;
using Opsive.UltimateCharacterController.Character.Abilities.AI;
using Opsive.UltimateCharacterController.Character.Abilities.Items;
using Opsive.UltimateCharacterController.Character.Effects;
using Opsive.UltimateCharacterController.Character.MovementTypes;
using Opsive.UltimateCharacterController.Utility.Builders;
using UnityEngine;
using UnityEngine.AI;
using NativeEvents = Opsive.Shared.Events.EventHandler;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters.Control
{
    /// <summary>Owns character-specific controls and forwards native notifications to the deferred Lua event bus.</summary>
    internal sealed partial class CharacterControl : IDisposable
    {
        private readonly CharacterService.Record record;
        private readonly EntityService entities;
        private readonly Script script;
        private readonly HashSet<Ability> addedAbilities = new HashSet<Ability>();
        private readonly ResourceScope effectResources;
        private readonly Dictionary<Effect, ResourceScope> effectLeases = new Dictionary<Effect, ResourceScope>();
        private readonly HashSet<Effect> addedEffects = new HashSet<Effect>();
        private readonly HashSet<MovementType> addedMovement = new HashSet<MovementType>();
        private readonly Dictionary<Effect, bool> effectState = new Dictionary<Effect, bool>();
        private readonly int registrationFrame = Time.frameCount;
        private bool disposed;
        private bool reportedOverflow;
        private bool observedActiveFrame;
        private ScriptMovementAbility movement;
        internal UltimateCharacterLocomotion Native => record.Locomotion;
        internal bool Alive => !disposed && record.Alive;
        internal bool MutationReady => Alive && observedActiveFrame && Native.isActiveAndEnabled && Native.ActiveMovementType != null && Time.frameCount > registrationFrame;

        internal CharacterControl(CharacterService.Record record, EntityService entities, Script script)
        {
            this.record = record;
            this.entities = entities;
            this.script = script;
            effectResources = record.Entity.Scope.CreateChild("character-effects");
            var root = record.Entity.Object;
            NativeEvents.RegisterEvent<Ability, bool>(root, "OnCharacterAbilityActive", OnAbility);
            NativeEvents.RegisterEvent<ItemAbility, bool>(root, "OnCharacterItemAbilityActive", OnItemAbility);
            NativeEvents.RegisterEvent<MovementType, bool>(root, "OnCharacterChangeMovementType", OnMovementType);
            NativeEvents.RegisterEvent<bool>(root, "OnCharacterGrounded", OnGrounded);
            NativeEvents.RegisterEvent<bool>(root, "OnCharacterMoving", OnMoving);
            NativeEvents.RegisterEvent<float>(root, "OnCharacterLand", OnLand);
            NativeEvents.RegisterEvent<float>(root, "OnCharacterChangeTimeScale", OnTimeScale);
            NativeEvents.RegisterEvent<bool>(root, "OnCharacterActivate", OnActivate);
            NativeEvents.RegisterEvent<Transform>(root, "OnCharacterChangeMovingPlatforms", OnPlatform);
            foreach (var effect in Effects()) effectState[effect] = effect.IsActive;
        }

        internal void Check(bool active = false)
        {
            if (!Alive) throw new ScriptRuntimeException("Character is no longer alive.");
            if (active)
            {
                ExecutionPolicy.RequireOwnership(record.Entity.Scope);
                Horizen.Networking.NetworkAuthority.RequireNativeOffline(record.Entity.Object);
            }
            if (active && (!Application.isPlaying || !Native.isActiveAndEnabled || Native.ActiveMovementType == null))
                throw new ScriptRuntimeException("An active initialized Play Mode character is required.");
#if ULTIMATE_CHARACTER_CONTROLLER_MULTIPLAYER
            if (active && Native.NetworkInfo != null)
                throw new ScriptRuntimeException("Use Network.Characters for supported server-owned commands.");
#endif
        }

        internal void CheckMutation()
        {
            Check(true);
            if (!observedActiveFrame || Time.frameCount <= registrationFrame)
                throw new ScriptRuntimeException("Wait for the character's first active frame before changing its native ability, effect or movement-type configuration.");
        }

        internal Ability[] Abilities() => (Native.Abilities ?? Array.Empty<Ability>()).Concat(Native.ItemAbilities ?? Array.Empty<ItemAbility>()).Where(a => a != null).ToArray();
        internal Effect[] Effects() => (Native.Effects ?? Array.Empty<Effect>()).Where(e => e != null).ToArray();
        internal MovementType[] MovementTypes() => (Native.MovementTypes ?? Array.Empty<MovementType>()).Where(m => m != null).ToArray();
        internal Ability FindAbility(string name, int occurrence = 1) => Find(Abilities(), CharacterTypeRegistry.Alias(name), occurrence);
        internal Effect FindEffect(string name, int occurrence = 1) => Find(Effects(), name, occurrence);
        internal MovementType FindMovement(string name) => Find(MovementTypes(), name, 1);

        private static T Find<T>(IEnumerable<T> list, string name, int occurrence) where T : class
        {
            foreach (var entry in list)
                if ((CharacterTypeRegistry.Name(entry).Equals(name, StringComparison.OrdinalIgnoreCase) || entry.GetType().Name.Equals(name, StringComparison.OrdinalIgnoreCase)) && --occurrence == 0) return entry;
            return null;
        }

        internal bool Contains(object value) => value is Ability ability ? Abilities().Contains(ability) : value is Effect effect ? Effects().Contains(effect) : value is MovementType type && MovementTypes().Contains(type);

        /// <summary>Preflights the same explicit dependency and capacity checks used by native installation.</summary>
        private List<string> AbilityInstallationIssues(Type type)
        {
            var issues = new List<string>();
            if (!CharacterTypeRegistry.CanAdd(type)) issues.Add("Ability requires authored native dependencies: " + type.Name);
            if (type != typeof(Generic) && Abilities().Any(a => a.GetType() == type)) issues.Add("Ability already installed.");
            if (Abilities().Length >= 128) issues.Add("Ability capacity exceeded.");
            if (typeof(ItemAbility).IsAssignableFrom(type) && Native.GetComponent<Opsive.UltimateCharacterController.Inventory.InventoryBase>() == null)
                issues.Add("Item abilities require an initialized inventory.");
            if (typeof(NavMeshAgentMovement).IsAssignableFrom(type) && Native.GetComponent<NavMeshAgent>() == null)
                issues.Add("Navigation abilities require a NavMeshAgent.");
            if (typeof(PathfindingMovement).IsAssignableFrom(type) && Abilities().Any(a => a is PathfindingMovement)) issues.Add("A pathfinding ability is already installed.");
            var required = new HashSet<Type>();
            foreach (RequireComponent requirement in type.GetCustomAttributes(typeof(RequireComponent), true))
                foreach (var dependency in new[] { requirement.m_Type0, requirement.m_Type1, requirement.m_Type2 })
                    if (dependency != null && required.Add(dependency) && Native.GetComponent(dependency) == null) issues.Add("Missing required component: " + dependency.Name);
            return issues;
        }

        internal DynValue InspectAbilityInstallation(string name, DynValue options)
        {
            Check();
            var type = CharacterTypeRegistry.Resolve("ability", name);
            var issues = AbilityInstallationIssues(type);
            if (!MutationReady) issues.Add("Wait for native initialization.");
            if (!record.Entity.Owned) issues.Add("Runtime installation requires an owned character.");
            if (Horizen.Networking.NetworkAuthority.SessionActive || Horizen.Networking.NetworkAuthority.IsNetworked(record.Entity.Object) || Horizen.Networking.NetworkAuthority.IsRecipeSimulation(record.Entity.Object)) issues.Add("Use the authoritative construction path during multiplayer.");
            try { CharacterProperties.Prepare(type, options); }
            catch (Exception error) { issues.Add(error.Message); }
            var result = new Table(script); var reasons = new Table(script);
            foreach (var issue in issues) reasons.Set(reasons.Length + 1, DynValue.NewString(issue));
            result.Set("canInstall", DynValue.NewBoolean(issues.Count == 0)); result.Set("reasons", DynValue.NewTable(reasons));
            result.Set("nativeType", DynValue.NewString(type.FullName));
            return DynValue.NewTable(result);
        }

        internal Ability AddAbility(string name, DynValue options)
        {
            CheckMutation();
            ExecutionPolicy.RequireAllocation(record.Entity.Scope);
            var type = CharacterTypeRegistry.Resolve("ability", name);
            if (!record.Entity.Owned) throw new InvalidOperationException("Ability installation requires an owned character.");
            var issues = AbilityInstallationIssues(type);
            if (issues.Count != 0) throw new InvalidOperationException(string.Join("; ", issues));
            var values = CharacterProperties.Prepare(type, options);
            var portable = CopyAdditionOptions(options);
            var before = Abilities();
            Ability ability = null;
            try
            {
                ability = AbilityBuilder.AddAbility(Native, type);
                if (record.Controller != "player")
                {
                    if (ability.StartType != Ability.AbilityStartType.Automatic) ability.StartType = Ability.AbilityStartType.Manual;
                    if (ability.StopType != Ability.AbilityStopType.Automatic) ability.StopType = Ability.AbilityStopType.Manual;
                }
                CharacterProperties.Apply(ability, values);
                ability.Start();
                addedAbilities.Add(ability);
                recipeAdditions[ability] = ("nativeAbilities", name, portable);
                return ability;
            }
            catch
            {
                // The vendor setter can throw after inserting the object.
                foreach (var inserted in Abilities().Where(a => !before.Contains(a)).ToArray())
                    RemoveAbilityCore(inserted);
                throw;
            }
        }

        internal bool StartAbility(Ability ability)
        {
            Check(true);
            if (ability == null || !Contains(ability)) return false;
            if (ability is ScriptMovementAbility) throw new InvalidOperationException("Use move/stop to control scripted movement.");
            return ability is ItemAbility item ? Native.TryStartAbility(item, false) : Native.TryStartAbility(ability);
        }

        internal bool StopAbility(Ability ability, bool force = false)
        {
            Check(true);
            return ability != null && Contains(ability) && Native.TryStopAbility(ability, force);
        }

        internal void RemoveAbility(Ability ability)
        {
            CheckMutation();
            ExecutionPolicy.RequireOwnership(record.Entity.Scope);
            if (!addedAbilities.Contains(ability) || ability == movement || !Contains(ability))
                throw new InvalidOperationException("Only bridge-added abilities may be removed; core and prefab dependencies are retained.");
            // Existing configured index references cannot be rewritten safely without vendor-specific metadata.
            var group = ability is ItemAbility ? (Ability[])Native.ItemAbilities : Native.Abilities;
            var index = Array.IndexOf(group, ability);
            if (index < 0 || group.Any(entry => entry == null || entry.IsActive) || group.Skip(index).Any(entry => !addedAbilities.Contains(entry) || entry == movement))
                throw new InvalidOperationException("Stop the group and remove only within the bridge-added suffix.");
            RemoveAbilityCore(ability);
            addedAbilities.Remove(ability); recipeAdditions.Remove(ability); configuredProperties.Remove(ability); editedAudio.Remove(ability);
        }

        private void RemoveAbilityCore(Ability ability)
        {
            if (ability.IsActive && !Native.TryStopAbility(ability, true)) throw new InvalidOperationException("Native ability refused to stop.");
            ability.OnDestroy();
            AbilityBuilder.RemoveAbility(Native, ability);
            var group = ability is ItemAbility ? (Ability[])Native.ItemAbilities : Native.Abilities;
            if (group != null) for (var i = 0; i < group.Length; i++) if (group[i] != null) group[i].Index = i;
        }

        internal void Reorder(Ability ability, int target)
        {
            CheckMutation();
            ExecutionPolicy.RequireOwnership(record.Entity.Scope);
            var group = ability is ItemAbility ? (Ability[])Native.ItemAbilities : Native.Abilities;
            if (group == null || target < 0 || target >= group.Length || !addedAbilities.Contains(ability)) throw new InvalidOperationException("Invalid native ability reorder.");
            var source = Array.IndexOf(group, ability);
            if (source < 0 || group.Any(a => a.IsActive)) throw new InvalidOperationException("Stop all abilities in the native group before reordering.");
            for (var i = Math.Min(source, target); i <= Math.Max(source, target); i++)
                if (!addedAbilities.Contains(group[i]) || group[i] == movement) throw new InvalidOperationException("Only the bridge-added suffix can be reordered.");
            var list = group.ToList(); list.RemoveAt(source); list.Insert(target, ability);
            for (var i = 0; i < list.Count; i++) list[i].Index = i;
            if (ability is ItemAbility) Native.ItemAbilities = list.Cast<ItemAbility>().ToArray();
            else Native.Abilities = list.ToArray();
        }

        internal Effect AddEffect(string name, DynValue options, AudioClip[] clips = null)
        {
            CheckMutation();
            ExecutionPolicy.RequireAllocation(record.Entity.Scope);
            var type = CharacterTypeRegistry.Resolve("effect", name);
            if (!record.Entity.Owned) throw new InvalidOperationException("Dynamic effects require an engine-owned character.");
            if (type == typeof(RuntimeAudioClipEffect) && (clips == null || clips.Length == 0 || clips.Any(clip => clip == null))) throw new InvalidOperationException("Use effects:addAudio to resolve Addressable clips.");
            if (type != typeof(RuntimeAudioClipEffect) && clips != null) throw new ArgumentException("Audio clips require PlayAudioClip.");
            var values = CharacterProperties.Prepare(type, options);
            var portable = CopyAdditionOptions(options);
            if (Effects().Length >= 64) throw new InvalidOperationException("Effect capacity exceeded.");
            if (values.Any(value => value.Property.Name == "StartWhenEnabled" && (bool)value.Value)) throw new InvalidOperationException("Start dynamic effects explicitly after installation.");
            var effect = (Effect)Activator.CreateInstance(type);
            if (effect is RuntimeAudioClipEffect audio) audio.AudioClipSet = new AudioClipSet { AudioClips = clips };
            var before = Native.Effects ?? Array.Empty<Effect>();
            try
            {
                Native.Effects = before.Concat(new[] { effect }).ToArray();
                CharacterProperties.Apply(effect, values);
                effect.Start();
                addedEffects.Add(effect);
                if (type != typeof(RuntimeAudioClipEffect)) recipeAdditions[effect] = ("nativeEffects", name, portable);
                effectState[effect] = false;
                PollEffects();
                return effect;
            }
            catch
            {
                if (Contains(effect)) { if (effect.IsActive) StopEffect(effect); effect.OnDestroy(); Native.Effects = before; }
                throw;
            }
        }

        // The inspected UCC build assigns the start index after incrementing the count and does not fix
        // shifted indices on removal. Normalize native indices when invoking the public effect methods.
        private void NormalizeEffects()
        {
            for (var i = 0; i < Native.ActiveEffectsCount; i++)
                if (Native.ActiveEffects[i] != null) Native.ActiveEffects[i].ActiveIndex = i;
        }

        internal bool StartEffect(Effect effect)
        {
            Check(true);
            if (effect == null || !Contains(effect)) return false;
            NormalizeEffects();
            if (Native.ActiveEffectsCount != 0 && (effect is RuntimeBossStomp || effect is RuntimeAudioClipEffect || Native.ActiveEffects.Take(Native.ActiveEffectsCount).Any(active => active is RuntimeBossStomp || active is RuntimeAudioClipEffect))) return false;
            try { return Native.TryStartEffect(effect); }
            catch
            {
                NormalizeEffects();
                if (effect.IsActive) Native.TryStopEffect(effect);
                throw;
            }
            finally { NormalizeEffects(); PollEffects(); }
        }

        internal ResourceScope EffectResourceScope(Effect effect)
        {
            if (!addedEffects.Contains(effect) || !Contains(effect)) throw new InvalidOperationException("Effect not installed.");
            if (!effectLeases.TryGetValue(effect, out var owner))
            {
                owner = effectResources.CreateChild("effect-audio");
                effectLeases.Add(effect, owner);
            }
            return owner;
        }

        internal bool StopEffect(Effect effect)
        {
            Check(true);
            if (effect == null || !Contains(effect)) return false;
            NormalizeEffects();
            var result = Native.TryStopEffect(effect);
            NormalizeEffects(); PollEffects(); return result;
        }

        internal void RemoveEffect(Effect effect)
        {
            CheckMutation();
            ExecutionPolicy.RequireOwnership(record.Entity.Scope);
            if (!addedEffects.Contains(effect) || !Contains(effect)) throw new InvalidOperationException("Only bridge-added effects may be removed.");
            var all = Native.Effects;
            if (all[all.Length - 1] != effect) throw new InvalidOperationException("Remove the last effect first to preserve native index references.");
            if (effect.IsActive && !StopEffect(effect)) throw new InvalidOperationException("Native effect refused to stop.");
            effect.OnDestroy(); Native.Effects = all.Take(all.Length - 1).ToArray();
            addedEffects.Remove(effect); recipeAdditions.Remove(effect); configuredProperties.Remove(effect); effectState.Remove(effect);
            if (effectLeases.TryGetValue(effect, out var owner)) { effectLeases.Remove(effect); owner.Dispose(); }
        }

        internal MovementType AddMovement(string name)
        {
            CheckMutation();
            ExecutionPolicy.RequireAllocation(record.Entity.Scope);
            var type = CharacterTypeRegistry.Resolve("movementType", name);
            if (MovementTypes().Any(m => m.GetType() == type)) throw new InvalidOperationException("Movement type already exists.");
            var movementType = (MovementType)Activator.CreateInstance(type);
            var before = Native.MovementTypes;
            try
            {
                Native.MovementTypes = before.Concat(new[] { movementType }).ToArray();
                movementType.Initialize(Native); movementType.Awake();
                addedMovement.Add(movementType); recipeAdditions[movementType] = ("nativeMovementTypes", name, DynValue.Nil); return movementType;
            }
            catch { Native.MovementTypes = before; movementType.OnDestroy(); throw; }
        }

        internal void SetMovement(MovementType type)
        {
            Check(true);
            if (type == null || !Contains(type)) throw new InvalidOperationException("Movement type is not installed on the character.");
            if (type is LuaMovementType && Horizen.Networking.NetworkAuthority.SessionActive) throw new InvalidOperationException("Custom movement types require an offline world.");
            Native.SetMovementType(type.GetType());
        }

        internal void RemoveMovement(MovementType type)
        {
            CheckMutation();
            ExecutionPolicy.RequireOwnership(record.Entity.Scope);
            if (!addedMovement.Contains(type) || !Contains(type) || Native.ActiveMovementType == type)
                throw new InvalidOperationException("Only inactive bridge-added movement types may be removed.");
            if (Native.FirstPersonMovementTypeFullName == type.GetType().FullName || Native.ThirdPersonMovementTypeFullName == type.GetType().FullName)
                throw new InvalidOperationException("Switch the corresponding perspective to another movement type first.");
            type.OnDestroy(); Native.MovementTypes = MovementTypes().Where(m => m != type).ToArray(); addedMovement.Remove(type); recipeAdditions.Remove(type); configuredProperties.Remove(type);
        }

        private void CheckScriptControl()
        {
            Check(true);
            if (record.Controller == "player") throw new InvalidOperationException("Scripted movement is restricted to AI/Lua controllers until the possession/input stage.");
            if (Native.LookSource == null) throw new InvalidOperationException("Character has no initialized look source.");
        }

        private ScriptMovementAbility Movement()
        {
            CheckScriptControl();
            if (movement != null && Contains(movement)) return movement;
            movement = Native.GetAbility<ScriptMovementAbility>();
            if (movement != null) return movement;
            CheckMutation();
            movement = new ScriptMovementAbility { StartType = Ability.AbilityStartType.Manual, StopType = Ability.AbilityStopType.Manual };
            Native.Abilities = (Native.Abilities ?? Array.Empty<Ability>()).Concat(new Ability[] { movement }).ToArray();
            movement.Start(); addedAbilities.Add(movement);
            return movement;
        }

        /// <summary>Installs the existing native script movement bridge before logical possession.</summary>
        internal void PrepareRecipeMovement() => Movement();

        internal bool Move(Vector2 input, bool world)
        {
            var command = Movement();
            StopNavigation();
            command.RequestedInput = Vector2.ClampMagnitude(input, 1); command.WorldSpace = world;
            return command.IsActive || Native.TryStartAbility(command);
        }

        internal bool Face(Vector3 direction, float rate)
        {
            if (direction.sqrMagnitude < 0.000001f || float.IsInfinity(direction.sqrMagnitude) || rate <= 0 || rate > 3600) throw new ArgumentException("Invalid facing direction or turn rate.");
            var command = Movement(); StopNavigation(); command.Facing = direction.normalized; command.TurnRate = rate;
            return command.IsActive || Native.TryStartAbility(command);
        }

        internal void Stop()
        {
            CheckScriptControl();
            if (movement != null && movement.IsActive) Native.TryStopAbility(movement, true);
            StopNavigation();
        }

        private void StopNavigation()
        {
            var navigation = Native.GetAbility<NavMeshAgentMovement>();
            if (navigation != null && navigation.IsActive && !Native.TryStopAbility(navigation, true)) throw new InvalidOperationException("Navigation refused to stop.");
            var agent = Native.GetComponent<NavMeshAgent>();
            if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh && agent.hasPath) { agent.isStopped = true; agent.ResetPath(); }
        }

        internal NavMeshAgentMovement Navigation()
        {
            CheckScriptControl();
            var navigation = Native.GetAbility<NavMeshAgentMovement>();
            var agent = Native.GetComponent<NavMeshAgent>();
            if (navigation == null || agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh) throw new InvalidOperationException("An initialized agent on a baked NavMesh is required.");
            return navigation;
        }

        internal bool MoveTo(Vector3 target)
        {
            var navigation = Navigation();
            if (movement != null && movement.IsActive) Native.TryStopAbility(movement, true);
            var accepted = navigation.SetDestination(target);
            if (accepted && !navigation.IsActive) { StopNavigation(); return false; }
            return accepted;
        }

        internal void Poll()
        {
            if (!Alive) return;
            if (Native.isActiveAndEnabled && Native.ActiveMovementType != null && Time.frameCount > registrationFrame) observedActiveFrame = true;
            if (!Native.isActiveAndEnabled) return;
#if ULTIMATE_CHARACTER_CONTROLLER_MULTIPLAYER
            if (Native.NetworkInfo == null) NormalizeEffects();
#else
            NormalizeEffects();
#endif
            PollCustomCapabilities();
            PollEffects();
        }

        internal void PollEffects()
        {
            var effects = Native.Effects ?? Array.Empty<Effect>();
            foreach (var effect in effects)
            {
                if (effect == null) continue;
                var active = effect.IsActive;
                if ((!effectState.TryGetValue(effect, out var previous) && active) || previous != active)
                    OnNativeType("effect", effect, active);
                effectState[effect] = active;
            }
            if (effectState.Count > effects.Length)
                foreach (var effect in effectState.Keys.Where(e => !effects.Contains(e)).ToArray()) effectState.Remove(effect);
        }

        private void Emit(string name, DynValue data)
        {
            if (!Alive || record.Entity.PendingPublication) return;
            // Native simulation must not fail because a Lua event queue is full or is shutting down.
            try { entities.Events.Emit(record.Entity.Id + ":" + name, data); }
            catch (Exception ex) { if (!reportedOverflow) { reportedOverflow = true; Debug.LogWarning("Horizen character event dropped: " + ex.Message); } }
        }
        private void OnNativeType(string category, object value, bool active)
        {
            if (value == null || !Alive) return;
            var payload = new Table(script);
            payload.Set("type", DynValue.NewString(CharacterTypeRegistry.Name(value)));
            payload.Set("active", DynValue.NewBoolean(active));
            if (value is Ability ability) payload.Set("index", DynValue.NewNumber(ability.Index + 1));
            if (value is Effect effect) payload.Set("index", DynValue.NewNumber(effect.Index + 1));
            var data = DynValue.NewTable(payload);
            Emit(category + "Changed", data);
            Emit(category + (active ? "Started" : "Stopped"), data);
        }
        private void OnAbility(Ability value, bool active) => OnNativeType("ability", value, active);
        private void OnItemAbility(ItemAbility value, bool active) => OnNativeType("itemAbility", value, active);
        private void OnMovementType(MovementType value, bool active) => OnNativeType("movementType", value, active);
        private void OnGrounded(bool value) { Emit("groundedChanged", DynValue.NewBoolean(value)); if (!value) Emit("airborne", DynValue.True); }
        private void OnMoving(bool value) => Emit("movingChanged", DynValue.NewBoolean(value));
        private void OnLand(float value) => Emit("land", DynValue.NewNumber(value));
        private void OnTimeScale(float value) => Emit("timeScaleChanged", DynValue.NewNumber(value));
        private void OnActivate(bool value) => Emit("characterActivated", DynValue.NewBoolean(value));
        private void OnPlatform(Transform value)
        {
            if (!Alive) return;
            var payload = new Table(script);
            payload.Set("attached", DynValue.NewBoolean(value != null));
            payload.Set("name", value == null ? DynValue.Nil : DynValue.NewString(value.name));
            Emit("movingPlatformChanged", DynValue.NewTable(payload));
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            var root = record.Entity.Object;
            if (root != null)
            {
                NativeEvents.UnregisterEvent<Ability, bool>(root, "OnCharacterAbilityActive", OnAbility);
                NativeEvents.UnregisterEvent<ItemAbility, bool>(root, "OnCharacterItemAbilityActive", OnItemAbility);
                NativeEvents.UnregisterEvent<MovementType, bool>(root, "OnCharacterChangeMovementType", OnMovementType);
                NativeEvents.UnregisterEvent<bool>(root, "OnCharacterGrounded", OnGrounded);
                NativeEvents.UnregisterEvent<bool>(root, "OnCharacterMoving", OnMoving);
                NativeEvents.UnregisterEvent<float>(root, "OnCharacterLand", OnLand);
                NativeEvents.UnregisterEvent<float>(root, "OnCharacterChangeTimeScale", OnTimeScale);
                NativeEvents.UnregisterEvent<bool>(root, "OnCharacterActivate", OnActivate);
                NativeEvents.UnregisterEvent<Transform>(root, "OnCharacterChangeMovingPlatforms", OnPlatform);
                // Scope disposal can detach non-owned scene characters without destroying them.
                if (movement != null && Native != null && movement.IsActive) Native.TryStopAbility(movement, true);
                // UCC's controller does not dispose its effects in OnDestroy in the inspected revision.
                // Explicitly clean up bridge-added effects when the registry releases them.
                if (Native != null && addedEffects.Count != 0)
                {
                    NormalizeEffects();
                    foreach (var effect in addedEffects.Where(e => Effects().Contains(e)))
                    {
                        if (effect.IsActive) { Native.TryStopEffect(effect); NormalizeEffects(); }
                        if (record.Entity.Owned || record.Entity.DestroyNative) effect.OnDestroy();
                    }
                }
            }
            effectLeases.Clear(); effectResources.Dispose();
            effectState.Clear(); recipeAdditions.Clear(); configuredProperties.Clear(); editedAudio.Clear(); addedAbilities.Clear(); addedEffects.Clear(); addedMovement.Clear();
        }
    }
}
