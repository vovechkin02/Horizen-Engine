using System;
using System.Linq;
using Horizen.Assets;
using Horizen.Characters.Construction;
using Horizen.Entities;
using Horizen.Networking;
using Horizen.Gameplay.Animation;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Character.Abilities;
using Opsive.UltimateCharacterController.Traits;
using UnityEngine;
using NativeAttribute = Opsive.UltimateCharacterController.Traits.Attribute;
using NativeEvents = Opsive.Shared.Events.EventHandler;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters.Presentation
{
    /// <summary>Native health, attribute, respawn and presentation bindings for one character.</summary>
    internal sealed class CharacterPresentation : IDisposable
    {
        private readonly Script script;
        private readonly CharacterService.Record record;
        private readonly EntityService entities;
        private readonly AssetService assets;
        private readonly LuaScheduler scheduler;
        private readonly GameObject root;
        private readonly CharacterAnimatorConfiguration animatorConfiguration;
        private bool disposed;
        private bool modifiedVisuals;
        internal bool HasUnportablePresentation => modifiedVisuals || animatorConfiguration.HasOverrides;

        internal CharacterPresentation(Script script, CharacterService.Record record, EntityService entities, AssetService assets, LuaScheduler scheduler)
        {
            this.script = script;
            this.record = record;
            this.entities = entities;
            this.assets = assets;
            this.scheduler = scheduler;
            root = record.Entity.Object;
            animatorConfiguration = new CharacterAnimatorConfiguration(record, assets, scheduler);
            NativeEvents.RegisterEvent<float, Vector3, Vector3, GameObject, Collider>(root, "OnHealthDamage", OnDamage);
            NativeEvents.RegisterEvent<float>(root, "OnHealthHeal", OnHeal);
            NativeEvents.RegisterEvent<Vector3, Vector3, GameObject>(root, "OnDeath", OnDeath);
            NativeEvents.RegisterEvent(root, "OnRespawn", OnRespawn);
            NativeEvents.RegisterEvent<NativeAttribute>(root, "OnAttributeUpdateValue", OnAttribute);
            NativeEvents.RegisterEvent<GameObject>(root, "OnCharacterSwitchModels", OnModel);
        }

        private Health Health => Require(root.GetComponent<Health>(), "health");
        private AttributeManager Attributes => Require(root.GetComponent<AttributeManager>(), "attributes");
        private Respawner Respawner => Require(root.GetComponent<Respawner>(), "respawner");
        private ModelManager Models => Require(root.GetComponent<ModelManager>(), "model manager");
        private GameObject Model => root.GetComponent<ModelManager>()?.ActiveModel ?? root;
        private Animator Animator => Require(Model.GetComponentInChildren<Animator>(true), "animator");
        private CharacterIK IK => Require(Model.GetComponentInChildren<CharacterIK>(true), "character IK");
        private static T Require<T>(T value, string name) where T : UnityEngine.Object => value != null ? value : throw new ScriptRuntimeException("Missing native " + name + ".");
        private static DynValue Num(float value) => DynValue.NewNumber(value);
        private static DynValue Bool(bool value) => DynValue.NewBoolean(value);
        private static DynValue Done(Action action) { action(); return DynValue.Nil; }
        private static float Positive(DynValue value, float maximum = 1000000)
        {
            var number = Number(value);
            if (number < 0 || number > maximum) throw new ScriptRuntimeException("Number is outside the supported nonnegative range.");
            return number;
        }
        private NativeAttribute Attribute(DynValue name) => Attributes.GetAttribute(String(name)) ?? throw new ScriptRuntimeException("Unknown attribute.");
        private Table Module(string name)
        {
            var table = new Table(script);
            record.Entity.Handle.Table.Set(name, DynValue.NewTable(table));
            return table;
        }
        private void Method(Table table, string name, int min, int max, Func<CallbackArguments, DynValue> action, bool mutation = false)
        {
            Bind(table, name, min + 1, max + 1, args =>
            {
                if (args[0].Type != DataType.Table || args[0].Table != table || disposed || !record.Alive) throw new ScriptRuntimeException("Invalid or stale character receiver.");
                if (mutation) NetworkAuthority.RequireScriptMutation(record.Entity);
                record.Control.Check(mutation);
                return action(args);
            });
        }

        /// <summary>Registers scoped Lua modules without exposing CLR objects.</summary>
        internal void Register()
        {
            var health = Module("health");
            Method(health, "isAvailable", 0, 0, a => Bool(root.GetComponent<Health>() != null));
            Method(health, "isAlive", 0, 0, a => Bool(Health.IsAlive()));
            Method(health, "get", 0, 0, a => Num(Health.HealthValue));
            Method(health, "getMaximum", 0, 0, a => Num(Health.HealthAttribute?.MaxValue ?? 0));
            Method(health, "getShield", 0, 0, a => Num(Health.ShieldValue));
            Method(health, "getShieldMaximum", 0, 0, a => Num(Health.ShieldAttribute?.MaxValue ?? 0));
            Method(health, "heal", 1, 1, a => Bool(Health.IsAlive() && Health.Heal(Positive(a[1]))), true);
            Method(health, "damage", 1, 2, a => Done(() => Damage(Positive(a[1]), a.Count == 3 ? Table(a[2]) : null)), true);
            Method(health, "kill", 0, 0, a => Done(() => Health.ImmediateDeath()), true);
            Method(health, "setInvincible", 1, 1, a => Done(() => Health.Invincible = Boolean(a[1])), true);
            Method(health, "isInvincible", 0, 0, a => Bool(Health.Invincible));
            Method(health, "setShield", 1, 1, a => Done(() => { if (!Health.IsAlive()) throw new ScriptRuntimeException("Respawn the character before changing shield values."); if (Health.ShieldAttribute == null) throw new ScriptRuntimeException("No shield attribute configured."); Health.ShieldValue = Positive(a[1]); }), true);
            Method(health, "setShieldAttribute", 1, 1, a => Done(() => { var attribute = Attribute(a[1]); if (attribute == Health.HealthAttribute) throw new ScriptRuntimeException("Shield cannot be the health attribute."); Health.ShieldAttributeName = attribute.Name; }), true);
            Method(health, "setFallDamage", 1, 1, a => Done(() => Require(root.GetComponent<CharacterHealth>(), "character health").ApplyFallDamage = Boolean(a[1])), true);
            Method(health, "configureFallDamage", 4, 4, a => Done(() =>
            {
                var minHeight = Positive(a[1]); var min = Positive(a[2]); var max = Positive(a[3]); var deathHeight = Positive(a[4]);
                if (max < min || deathHeight < minHeight) throw new ScriptRuntimeException("Invalid fall damage range.");
                var value = Require(root.GetComponent<CharacterHealth>(), "character health");
                value.MinFallDamageHeight = minHeight; value.MinFallDamage = min; value.MaxFallDamage = max; value.DeathHeight = deathHeight;
            }), true);
            var attributes = Module("attributes");
            Method(attributes, "get", 1, 1, a => Snapshot(Attribute(a[1])));
            Method(attributes, "getAll", 0, 0, a =>
            {
                var list = new Table(script); var index = 0;
                foreach (var attribute in Attributes.Attributes ?? Array.Empty<NativeAttribute>()) if (attribute != null) list.Set(++index, Snapshot(attribute));
                return DynValue.NewTable(list);
            });
            Method(attributes, "set", 2, 2, a => Done(() => SetAttribute(Attribute(a[1]), Number(a[2]))), true);
            Method(attributes, "adjust", 2, 2, a => { var attribute = Attribute(a[1]); SetAttribute(attribute, attribute.Value + Number(a[2])); return Num(attribute.Value); }, true);
            Method(attributes, "configureAutoUpdate", 5, 5, a => Done(() =>
            {
                var attribute = Attribute(a[1]);
                if (!Enum.TryParse<NativeAttribute.AutoUpdateValue>(String(a[2]), true, out var mode) || !Enum.IsDefined(typeof(NativeAttribute.AutoUpdateValue), mode)) throw new ScriptRuntimeException("Unknown update mode.");
                var delay = Positive(a[3], 86400); var interval = Positive(a[4], 86400); var amount = Positive(a[5]);
                if (interval < 0.01f) throw new ScriptRuntimeException("Interval must be at least 0.01 seconds.");
                if (mode != NativeAttribute.AutoUpdateValue.None && (attribute == root.GetComponent<Health>()?.HealthAttribute || attribute == root.GetComponent<Health>()?.ShieldAttribute)) throw new ScriptRuntimeException("Health and shield auto-update require a game task using native heal/damage.");
                attribute.AutoUpdateValueType = NativeAttribute.AutoUpdateValue.None;
                attribute.AutoUpdateStartDelay = delay; attribute.AutoUpdateInterval = interval; attribute.AutoUpdateAmount = amount;
                attribute.AutoUpdateValueType = mode;
            }), true);
            var respawn = Module("respawn");
            // Respawn must also work for a deactivated dead character, but never for a network character.
            Method(respawn, "now", 0, 2, a => Done(() =>
            {
                CheckAuthority();
                if (Health.IsAlive()) throw new ScriptRuntimeException("Character is not dead.");
                if (a.Count == 1) Respawner.Respawn();
                else Respawner.Respawn(Vector(a[1]), a.Count == 3 ? Rotation(a[2]) : root.transform.rotation, true);
            }));
            Method(respawn, "cancel", 0, 0, a => Done(() => { CheckAuthority(); Respawner.CancelRespawn(); }));
            Method(respawn, "configure", 3, 3, a => Done(() =>
            {
                var automatic = Boolean(a[1]); var min = Positive(a[2], 86400); var max = Positive(a[3], 86400);
                if (max < min) throw new ScriptRuntimeException("Invalid respawn interval.");
                Respawner.MinRespawnTime = min; Respawner.MaxRespawnTime = max; Respawner.ScheduleRespawnOnDeath = automatic;
            }), true);
            RegisterPresentation();
        }

        private void CheckAuthority()
        {
            Horizen.Networking.NetworkAuthority.RequireOffline(root);
            if (!Application.isPlaying || record.Locomotion.ActiveMovementType == null) throw new ScriptRuntimeException("Initialized Play Mode character required.");
#if ULTIMATE_CHARACTER_CONTROLLER_MULTIPLAYER
            if (record.Locomotion.NetworkInfo != null) throw new ScriptRuntimeException("Networked mutations require the authority adapter.");
#endif
        }

        private void Damage(float amount, Table options)
        {
            if (amount == 0 || !Health.IsAlive()) return;
            if (options == null) { Health.Damage(amount); return; }
            var position = options.Get("position").IsNil() ? root.transform.position : Vector(options.Get("position"));
            var direction = options.Get("direction").IsNil() ? Vector3.zero : Vector(options.Get("direction"));
            var force = options.Get("force").IsNil() ? 0 : Positive(options.Get("force"));
            var attacker = options.Get("attacker").IsNil() ? null : entities.Resolve(options.Get("attacker")).Object;
            Health.Damage(amount, position, direction.normalized, force, attacker);
        }

        private void SetAttribute(NativeAttribute attribute, float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) throw new ScriptRuntimeException("Invalid attribute value.");
            var health = root.GetComponent<Health>();
            if (health != null && !health.IsAlive() && attribute == health.ShieldAttribute) throw new ScriptRuntimeException("Respawn before changing shield values.");
            if (health != null && attribute == health.HealthAttribute) throw new ScriptRuntimeException("Use health:damage or health:heal to preserve death and damage semantics.");
            attribute.Value = value;
        }

        private DynValue Snapshot(NativeAttribute attribute)
        {
            var value = new Table(script);
            value.Set("name", DynValue.NewString(attribute.Name)); value.Set("value", Num(attribute.Value));
            value.Set("min", Num(attribute.MinValue)); value.Set("max", Num(attribute.MaxValue));
            value.Set("autoUpdate", DynValue.NewString(attribute.AutoUpdateValueType.ToString()));
            return DynValue.NewTable(value);
        }

        private void RegisterPresentation()
        {
            var models = Module("models");
            Method(models, "getAll", 0, 0, a =>
            {
                var list = new Table(script); var index = 0;
                foreach (var model in Models.AvailableModels ?? Array.Empty<GameObject>()) list.Set(++index, DynValue.NewString(model.name));
                return DynValue.NewTable(list);
            });
            Method(models, "getActive", 0, 0, a => DynValue.NewString(Model.name));
            Method(models, "setActive", 1, 1, a => Done(() =>
            {
                var name = String(a[1]); var matches = Models.AvailableModels.Where(m => m != null && m.name == name).ToArray();
                if (matches.Length != 1) throw new ScriptRuntimeException("Missing or ambiguous model name.");
                Models.ActiveModel = matches[0];
            }), true);
            Method(models, "setMaterial", 3, 3, a => LoadMaterial(String(a[1]), Number(a[2]), String(a[3])), true);
            Method(models, "attach", 2, 2, a => Attach(String(a[1]), String(a[2])), true);
            var ragdoll = Module("ragdoll");
            Method(ragdoll, "isAvailable", 0, 0, a => Bool(record.Locomotion.GetAbility<Ragdoll>() != null));
            Method(ragdoll, "isActive", 0, 0, a => Bool(record.Locomotion.GetAbility<Ragdoll>()?.IsActive ?? false));
            Method(ragdoll, "start", 0, 0, a => Bool(record.Control.StartAbility(record.Locomotion.GetAbility<Ragdoll>())), true);
            Method(ragdoll, "stop", 0, 0, a => Bool(record.Control.StopAbility(record.Locomotion.GetAbility<Ragdoll>())), true);
            var animation = Module("animation");
            Method(animation, "isAvailable", 0, 0, a => Bool(Model.GetComponentInChildren<Animator>(true) != null));
            Method(animation, "getState", 0, 0, a => Num(Animator.GetCurrentAnimatorStateInfo(0).fullPathHash));
            Method(animation, "getBone", 1, 1, a =>
            {
                if (!Enum.TryParse<HumanBodyBones>(String(a[1]), true, out var bone) || !Enum.IsDefined(typeof(HumanBodyBones), bone) || bone == HumanBodyBones.LastBone || !Animator.isHuman) throw new ScriptRuntimeException("Valid humanoid bone required.");
                var transform = Animator.GetBoneTransform(bone);
                return transform == null ? DynValue.Nil : Vector(script, transform.position);
            });
            Method(animation, "setParameter", 2, 2, a => Done(() => SetParameter(String(a[1]), a[2])), true);
            Method(animation, "trigger", 1, 1, a => Done(() => { var name = String(a[1]); Parameter(name, AnimatorControllerParameterType.Trigger); Animator.SetTrigger(name); }), true);
            Method(animation, "getParameters", 0, 0, a => AnimationBindings.Parameters(script, Animator));
            Method(animation, "getParameter", 1, 1, a => AnimationBindings.ReadParameter(Animator, String(a[1])));
            Method(animation, "getLayers", 0, 0, a => AnimationBindings.Layers(script, Animator));
            Method(animation, "getStateInfo", 0, 1, a => AnimationBindings.State(script, Animator, a.Count == 2 ? AnimationBindings.Layer(Animator, a[1]) : 0));
            Method(animation, "getNextState", 0, 1, a => AnimationBindings.State(script, Animator, a.Count == 2 ? AnimationBindings.Layer(Animator, a[1]) : 0, true));
            Method(animation, "setClipOverrides", 1, 1, a => animatorConfiguration.Set(Animator, Table(a[1])), true);
            Method(animation, "resetClipOverrides", 0, 0, a => Bool(animatorConfiguration.Reset(Animator)), true);
            Method(animation, "getClips", 0, 0, a => AnimationBindings.Clips(script, Animator));
            Method(animation, "resetTrigger", 1, 1, a => Done(() => AnimationBindings.Trigger(Animator, String(a[1]), true, true)), true);
            var ik = Module("ik");
            Method(ik, "isAvailable", 0, 0, a => Bool(Model.GetComponentInChildren<CharacterIK>(true) != null));
            Method(ik, "lookAt", 1, 1, a => Done(() => IK.SetLookAtPosition(true, Vector(a[1]))), true);
            Method(ik, "clearLookAt", 0, 0, a => Done(() => IK.SetLookAtPosition(false, Vector3.zero)), true);
            Method(ik, "setLookWeights", 3, 3, a => Done(() => { var body = Positive(a[1], 1); var head = Positive(a[2], 1); var eyes = Positive(a[3], 1); IK.LookAtBodyWeight = body; IK.LookAtHeadWeight = head; IK.LookAtEyesWeight = eyes; }), true);
            Method(ik, "setTarget", 2, 3, a => Done(() =>
            {
                if (!Enum.TryParse<CharacterIKBase.IKGoal>(String(a[1]), true, out var goal) || !Enum.IsDefined(typeof(CharacterIKBase.IKGoal), goal)) throw new ScriptRuntimeException("Unknown IK goal.");
                IK.SetAbilityIKTarget(a[2].IsNil() ? null : entities.Resolve(a[2]).Object.transform, goal, a.Count == 4 ? Positive(a[3], 60) : 0);
            }), true);
            Method(ik, "setHandWeights", 2, 2, a => Done(() => { var left = Positive(a[1], 1); var right = Positive(a[2], 1); IK.LeftHandWeight = left; IK.RightHandWeight = right; }), true);
        }

        private DynValue Attach(string address, string path)
        {
            var parent = path == "." ? Model.transform : Model.transform.Find(path);
            if (parent == null) throw new ScriptRuntimeException("Attachment path not found.");
            var staging = record.Entity.Scope.CreateChild("character-attachment");
            try
            {
                var load = assets.Load(address, "prefab", staging);
                return scheduler.Token(scheduler.CreateOperation(staging, operation =>
                {
                    if (!load.IsDone) return;
                    if (load.Error != null) throw new InvalidOperationException(load.Error);
                    NetworkAuthority.RequireScriptMutation(record.Entity);
                    record.Control.Check(true);
                    if (parent == null) throw new InvalidOperationException("Attachment parent was destroyed.");
                    var lease = assets.Resolve(load.Result);
                    var prefab = (GameObject)lease.Value;
                    if (prefab.GetComponentInChildren<UltimateCharacterLocomotion>(true) != null || prefab.GetComponentInChildren<Opsive.UltimateCharacterController.Items.CharacterItem>(true) != null || prefab.GetComponentInChildren<Collider>(true) != null || prefab.GetComponentInChildren<Rigidbody>(true) != null)
                        throw new InvalidOperationException("Attachment must be a visual-only prefab without colliders or native character/item controllers.");
                    var clone = UnityEngine.Object.Instantiate(prefab, parent, false);
                    try
                    {
                        var entity = entities.Register(clone, record.Entity.Scope, true);
                        lease.TransferTo(entity.Scope);
                        modifiedVisuals = true;
                        operation.Complete(entity.Handle);
                    }
                    catch { EntityService.DestroyObject(clone); throw; }
                }, staging.Dispose));
            }
            catch { staging.Dispose(); throw; }
        }

        private DynValue LoadMaterial(string path, float index, string address)
        {
            if (index < 0 || index > 127 || index != Mathf.Floor(index)) throw new ScriptRuntimeException("Invalid material slot.");
            var target = path == "." ? Model.transform : Model.transform.Find(path);
            var renderer = Require(target == null ? null : target.GetComponent<Renderer>(), "renderer");
            if (index >= renderer.sharedMaterials.Length) throw new ScriptRuntimeException("Material slot does not exist.");
            var staging = record.Entity.Scope.CreateChild("character-material");
            try
            {
                var load = assets.Load(address, "material", staging);
                return scheduler.Token(scheduler.CreateOperation(staging, operation =>
                {
                    if (!load.IsDone) return;
                    if (load.Error != null) throw new InvalidOperationException(load.Error);
                    NetworkAuthority.RequireScriptMutation(record.Entity);
                    record.Control.Check(true);
                    if (renderer == null) throw new InvalidOperationException("Renderer was destroyed.");
                    var lease = assets.Resolve(load.Result);
                    var materials = renderer.sharedMaterials;
                    if (index >= materials.Length) throw new InvalidOperationException("Material slot changed.");
                    materials[(int)index] = (Material)lease.Value;
                    lease.TransferTo(record.Entity.Scope);
                    renderer.sharedMaterials = materials;
                    modifiedVisuals = true;
                    operation.Complete(DynValue.True);
                }, staging.Dispose));
            }
            catch { staging.Dispose(); throw; }
        }
        private AnimatorControllerParameter Parameter(string name, AnimatorControllerParameterType? type = null)
        {
            // Native UCC parameters are controlled by its animator monitor; only game-defined parameters are writable.
            if (!name.StartsWith("Game_", StringComparison.Ordinal)) throw new ScriptRuntimeException("Custom writable animator parameters must use the Game_ prefix.");
            var parameter = Animator.parameters.FirstOrDefault(p => p.name == name);
            if (parameter == null || (type.HasValue && parameter.type != type.Value)) throw new ScriptRuntimeException("Missing or incompatible animator parameter.");
            return parameter;
        }
        private void SetParameter(string name, DynValue value)
        {
            switch (Parameter(name).type)
            {
                case AnimatorControllerParameterType.Bool: Animator.SetBool(name, Boolean(value)); break;
                case AnimatorControllerParameterType.Float: Animator.SetFloat(name, Number(value)); break;
                case AnimatorControllerParameterType.Int:
                    if (value.Type != DataType.Number || value.Number < int.MinValue || value.Number > int.MaxValue || Math.Truncate(value.Number) != value.Number) throw new ScriptRuntimeException("Expected integer.");
                    Animator.SetInteger(name, (int)value.Number); break;
                default: throw new ScriptRuntimeException("Use animation:trigger for triggers.");
            }
        }
        private void Emit(string name, Func<DynValue> value)
        {
            if (disposed || !record.Alive || record.Entity.PendingPublication) return;
            try { entities.Events.Emit(record.Entity.Id + ":" + name, value()); }
            catch (Exception exception) { Debug.LogWarning("Horizen character event: " + exception.Message); }
        }
        private DynValue DamageEvent(float? amount, Vector3 position, Vector3 force, GameObject attacker)
        {
            var table = new Table(script); if (amount.HasValue) table.Set("amount", Num(amount.Value));
            table.Set("position", Vector(script, position)); table.Set("force", Vector(script, force));
            table.Set("attacker", entities.Wrap(attacker)); return DynValue.NewTable(table);
        }
        private void OnDamage(float amount, Vector3 position, Vector3 force, GameObject attacker, Collider collider) => Emit("damage", () => DamageEvent(amount, position, force, attacker));
        private void OnHeal(float amount) => Emit("heal", () => Num(amount));
        private void OnDeath(Vector3 position, Vector3 force, GameObject attacker) => Emit("death", () => DamageEvent(null, position, force, attacker));
        private void OnRespawn() => Emit("respawn", () => DynValue.True);
        private void OnAttribute(NativeAttribute attribute) => Emit("attributeChanged", () => Snapshot(attribute));
        private void OnModel(GameObject model) => Emit("modelChanged", () => model == null ? DynValue.Nil : DynValue.NewString(model.name));
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            animatorConfiguration.Dispose();
            if (root == null) return;
            NativeEvents.UnregisterEvent<float, Vector3, Vector3, GameObject, Collider>(root, "OnHealthDamage", OnDamage);
            NativeEvents.UnregisterEvent<float>(root, "OnHealthHeal", OnHeal);
            NativeEvents.UnregisterEvent<Vector3, Vector3, GameObject>(root, "OnDeath", OnDeath);
            NativeEvents.UnregisterEvent(root, "OnRespawn", OnRespawn);
            NativeEvents.UnregisterEvent<NativeAttribute>(root, "OnAttributeUpdateValue", OnAttribute);
            NativeEvents.UnregisterEvent<GameObject>(root, "OnCharacterSwitchModels", OnModel);
        }
    }
}
