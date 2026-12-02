using System;
using System.Collections.Generic;
using Opsive.Shared.StateSystem;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Game;
using Opsive.UltimateCharacterController.Inventory;
using Opsive.UltimateCharacterController.Utility.Builders;
using Opsive.UltimateCharacterController.Character.MovementTypes;
using UnityEngine;
using Horizen.Characters.Presentation;
using Horizen.Characters.Construction;
using Horizen.Characters.Control;
using Opsive.UltimateCharacterController.Traits;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace Horizen.Characters
{
    /// <summary>Single native construction pipeline. All assets must be resolved before calling Build.</summary>
    public static class CharacterAssembler
    {
        /// <summary>Verifies the requested native movement types are installed and match their perspective.</summary>
        public static void ValidatePerspective(CharacterDefinition definition)
        {
            if (definition.perspective != "thirdPerson") MovementTypeName(definition.firstPersonMovementType, true);
            if (definition.perspective != "firstPerson") MovementTypeName(definition.thirdPersonMovementType, false);
        }

        private static string MovementTypeName(string name, bool firstPerson)
        {
            var type = CharacterTypeRegistry.Resolve("movementType", string.IsNullOrEmpty(name) ? (firstPerson ? "firstPersonCombat" : "thirdPersonAdventure") : name);
            var movement = (MovementType)Activator.CreateInstance(type);
            if (movement.FirstPersonPerspective != firstPerson) throw new ArgumentException("Movement type does not match the configured perspective.");
            return type.AssemblyQualifiedName;
        }

        /// <summary>Builds a new character root using the installed UCC runtime builders.</summary>
        public static UltimateCharacterLocomotion Build(GameObject root, CharacterDefinition definition, Func<string, string, Object> resolve, Action<GameObject[]> captureModels = null)
        {
            definition.Validate();
            ValidatePerspective(definition);
            if (root == null || root.GetComponent<UltimateCharacterLocomotion>() != null)
                throw new ArgumentException("Expected a new character root.");
            // The native builder owns a temporary global CharacterInitializer. Never interfere with another initializer.
            if (Application.isPlaying && CharacterInitializer.Instance != null)
                throw new InvalidOperationException("Another UCC CharacterInitializer is active.");
            var modelDefinitions = definition.ModelList();
            var models = new GameObject[modelDefinitions.Length];
            var controllers = new RuntimeAnimatorController[models.Length];
            var ai = definition.controller != "player";
            var input = Get<InputActionAsset>(definition.input, "inputActions", resolve);
            var material = Get<PhysicsMaterial>(definition.colliderMaterial, "physicsMaterial", resolve);
            var invisible = Get<Material>(definition.invisibleMaterial, "material", resolve);
            var collection = Get<ItemCollection>(definition.itemCollection, "itemCollection", resolve);
            var moving = Get<PersistablePreset>(definition.movingPreset, "statePreset", resolve);
            var moveTowards = Get<PersistablePreset>(definition.moveTowardsPreset, "statePreset", resolve);
            var rule = Get<ItemSetRuleBase>(definition.itemSetRule, "itemSetRule", resolve);
            if (definition.inventory && (collection.Categories == null || collection.Categories.Length == 0 || collection.Categories[0] == null))
                throw new ArgumentException("The item collection must have a default category.");
#if !ENABLE_INPUT_SYSTEM
            if (definition.controller == "player") throw new InvalidOperationException("Unity Input System is not enabled.");
#endif
            if (definition.controller == "player" && input.FindActionMap("Gameplay", false) == null)
                throw new ArgumentException("The input asset must contain a Gameplay action map.");
            root.SetActive(false);
            root.transform.SetPositionAndRotation(definition.position, definition.rotation.normalized);
            try
            {
                for (var i = 0; i < models.Length; i++)
                {
                    var prefab = Get<GameObject>(modelDefinitions[i].model, "prefab", resolve);
                    ValidateVisualPrefab(prefab);
                    models[i] = Object.Instantiate(prefab, root.transform, false);
                    models[i].name = prefab.name;
                    models[i].SetActive(true);
                    controllers[i] = Get<RuntimeAnimatorController>(modelDefinitions[i].animator, "animatorController", resolve);
                    if (controllers[i] == null && models[i].TryGetComponent<Animator>(out var animator)) controllers[i] = animator.runtimeAnimatorController;
                }
                // UCC's supported runtime builder initializes locomotion during AddEssentials, then adds movement types.
                // Keep the character unpublished until both builder passes have completed in this main-thread call.
                if (definition.attributes.Length != 0)
                    root.AddComponent<CharacterAttributeConfiguration>().Configure(definition.attributes);
                root.SetActive(true);
                var addAnimator = models.Length > 0 && Array.Exists(controllers, controller => controller != null);
                if ((definition.ik || definition.footEffects) && !addAnimator) throw new ArgumentException("Animated model required for IK or foot effects.");
                if (addAnimator && Array.Exists(controllers, controller => controller == null)) throw new ArgumentException("Every animated model must have a controller.");
                PrepareInitializer();
                CharacterBuilder.BuildCharacter(root, models.Length == 0 ? null : models, addAnimator, controllers,
                    definition.perspective == "thirdPerson" ? "" : MovementTypeName(definition.firstPersonMovementType, true),
                    definition.perspective == "firstPerson" ? "" : MovementTypeName(definition.thirdPersonMovementType, false),
                    definition.startingPerspective == "firstPerson", null, invisible, ai, true
#if ENABLE_INPUT_SYSTEM
                    , input
#endif
                    );
                var locomotion = root.GetComponent<UltimateCharacterLocomotion>();
                if (locomotion == null) throw new InvalidOperationException("UCC locomotion was not created.");
                AddPreset(root, locomotion, "Moving", moving);
                AddPreset(root, locomotion, "MoveTowards", moveTowards);
                // Explicit material replaces editor-only default AssetDatabase lookup.
                if (material != null)
                    foreach (var capsule in root.GetComponentsInChildren<CapsuleCollider>(true)) capsule.sharedMaterial = material;
#if FIRST_PERSON_CONTROLLER
                var stagedFirstPersonObjects = new HashSet<GameObject>();
#endif
                foreach (var arm in definition.arms)
                {
#if FIRST_PERSON_CONTROLLER
                    var parent = models.Length == 0 ? root : models[arm.modelIndex];
                    var container = CharacterBuilder.AddFirstPersonObjects(parent, false);
                    if (!container.gameObject.activeSelf) stagedFirstPersonObjects.Add(container.gameObject);
                    var prefab = Get<GameObject>(arm.model, "prefab", resolve);
                    ValidateVisualPrefab(prefab);
                    var instance = Object.Instantiate(prefab, container.transform, false);
                    instance.name = prefab.name;
                    ItemBuilder.AddFirstPersonArms(root, instance, Get<RuntimeAnimatorController>(arm.animator, "animatorController", resolve));
#else
                    throw new InvalidOperationException("First-person controller support is not enabled.");
#endif
                }
                foreach (var slot in definition.slots)
                {
                    var parent = slot.path.Length == 0 ? root.transform : root.transform.Find(slot.path);
                    if (parent == null) throw new ArgumentException("Item slot parent not found: " + slot.path);
                    ItemBuilder.AddItemSlot(parent.gameObject, slot.id);
                }
                if (definition.inventory || definition.health || definition.ik || definition.footEffects || definition.standardAbilities || definition.navigation)
                {
                    if (definition.navigation && root.GetComponent<UnityEngine.AI.NavMeshAgent>() == null)
                        root.AddComponent<UnityEngine.AI.NavMeshAgent>();
                    PrepareInitializer();
                    CharacterBuilder.BuildCharacterComponents(root, ai, definition.inventory, collection, rule,
                        definition.firstPersonItems, definition.health, definition.ik, definition.footEffects, definition.standardAbilities, definition.navigation);
                }
                if (locomotion == null || locomotion.MovementTypes == null || locomotion.MovementTypes.Length == 0)
                    throw new InvalidOperationException("UCC construction did not produce a usable locomotion component.");
#if FIRST_PERSON_CONTROLLER
                // The native first-person container reads inventory and slot counts in Awake.
                foreach (var container in stagedFirstPersonObjects) container.SetActive(true);
#endif
                if (!string.IsNullOrEmpty(definition.shieldAttribute))
                    root.GetComponent<CharacterHealth>().ShieldAttributeName = definition.shieldAttribute;
                if (definition.ragdoll) CharacterRagdollBuilder.Build(locomotion, models[0], definition.ragdollSettings, material);
                root.SetActive(definition.active);
                captureModels?.Invoke(models);
                return locomotion;
            }
            finally
            {
                // On native builder failure, remove only the initializer created during this call.
                if (Application.isPlaying && CharacterInitializer.Instance != null)
                    Object.DestroyImmediate(CharacterInitializer.Instance.gameObject);
            }
        }

        private static void PrepareInitializer()
        {
            if (!Application.isPlaying) return;
            CharacterInitializer.AutoInitialization = true;
            // Some builder passes add no components with deferred Awake callbacks.
            CharacterInitializer.Instance.OnAwake += () => { };
            CharacterInitializer.Instance.OnEnable += () => { };
        }

        private static void AddPreset(GameObject root, UltimateCharacterLocomotion locomotion, string name, PersistablePreset preset)
        {
            if (preset == null) return;
            var states = locomotion.States;
            if (states == null || states.Length == 0) throw new InvalidOperationException("Missing default locomotion state.");
            foreach (var state in states)
                if (state.Name == name)
                {
                    if (state.Preset != preset)
                    {
                        if (Application.isPlaying) throw new InvalidOperationException("Locomotion state already exists with another preset: " + name);
                        state.Preset = preset;
                    }
                    return;
                }
            var entry = new State(name, preset, null);
            if (Application.isPlaying)
            {
                StateManager.AddState(root, locomotion, states, entry, 0);
                if (Array.IndexOf(locomotion.States, entry) < 0) throw new InvalidOperationException("Failed to register state " + name);
            }
            else
            {
                var expanded = new State[states.Length + 1];
                expanded[0] = entry;
                Array.Copy(states, 0, expanded, 1, states.Length);
                locomotion.States = expanded;
            }
        }

        private static void ValidateVisualPrefab(GameObject prefab)
        {
            Horizen.Networking.NetworkAuthority.RequireLocalHierarchy(prefab);
            if (prefab == null || prefab.GetComponentInChildren<UltimateCharacterLocomotion>(true) != null)
                throw new ArgumentException("A visual model must not contain a character controller. Use Character.spawn for complete prefabs.");
        }

        private static T Get<T>(string address, string type, Func<string, string, Object> resolve) where T : Object
        {
            if (string.IsNullOrEmpty(address)) return null;
            var value = resolve(address, type) as T;
            if (value == null) throw new ArgumentException("Incorrect asset type at " + address);
            return value;
        }
    }
}
