using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Entities;
using Horizen.Assets;
using Opsive.Shared.Audio;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Opsive.Shared.StateSystem;
using Opsive.UltimateCharacterController.Character.Abilities;
using Opsive.UltimateCharacterController.Character.Abilities.Items;
using Opsive.UltimateCharacterController.Character.Effects;
using Opsive.UltimateCharacterController.Character.MovementTypes;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters.Control
{
    /// <summary>Stable Lua-facing character controls and identity-checked native object handles.</summary>
    internal sealed class CharacterControlBindings
    {
        private readonly Script script;
        private readonly CharacterService.Record record;
        private readonly CharacterControl control;
        private readonly EntityService entities;
        private readonly AssetService assets;
        private readonly LuaScheduler scheduler;
        private readonly Dictionary<object, DynValue> handles = new Dictionary<object, DynValue>();

        internal CharacterControlBindings(Script script, CharacterService.Record record, EntityService entities, AssetService assets, LuaScheduler scheduler)
        {
            this.script = script; this.record = record; this.entities = entities; this.assets = assets; this.scheduler = scheduler; control = record.Control;
        }

        internal static void RegisterCatalog(Script script, Table module)
        {
            Bind(module, "getTypes", 1, 1, args =>
            {
                var kind = String(args[0]);
                var list = new Table(script);
                var index = 0;
                foreach (var entry in CharacterTypeRegistry.Available(kind))
                {
                    var item = new Table(script);
                    item.Set("name", DynValue.NewString(entry.Name));
                    item.Set("canAdd", DynValue.NewBoolean(kind == "ability" ? CharacterTypeRegistry.CanAdd(entry.Type) : true));
                    if (kind == "effect" && entry.Name == "PlayAudioClip") item.Set("requiresAssets", DynValue.True);
                    item.Set("properties", CharacterProperties.List(script, entry.Type));
                    var requirements = new Table(script); var required = new HashSet<Type>();
                    foreach (RequireComponent requirement in entry.Type.GetCustomAttributes(typeof(RequireComponent), true))
                        foreach (var dependency in new[] { requirement.m_Type0, requirement.m_Type1, requirement.m_Type2 })
                            if (dependency != null && required.Add(dependency)) requirements.Set(requirements.Length + 1, DynValue.NewString(dependency.FullName));
                    item.Set("requiredComponents", DynValue.NewTable(requirements));
                    item.Set("requiresInventory", DynValue.NewBoolean(typeof(ItemAbility).IsAssignableFrom(entry.Type)));
                    item.Set("nativeType", DynValue.NewString(entry.Type.FullName));
                    list.Set(++index, DynValue.NewTable(item));
                }
                return DynValue.NewTable(list);
            });
        }

        internal void Register()
        {
            var character = record.Entity.Handle.Table;
            var locomotion = new Table(script);
            var abilities = new Table(script);
            var effects = new Table(script);
            var movementTypes = new Table(script);
            character.Set("locomotion", DynValue.NewTable(locomotion));
            character.Set("abilities", DynValue.NewTable(abilities));
            character.Set("effects", DynValue.NewTable(effects));
            character.Set("movementTypes", DynValue.NewTable(movementTypes));
            var native = control.Native;

            void Method(Table table, string name, int min, int max, Func<CallbackArguments, DynValue> action, bool active = false)
            {
                Bind(table, name, min + 1, max + 1, args =>
                {
                    if (args[0].Type != DataType.Table || args[0].Table != table) throw new ScriptRuntimeException("Expected receiver for " + name);
                    if (active) Horizen.Networking.NetworkAuthority.RequireScriptMutation(record.Entity);
                    control.Check(active); return action(args);
                });
            }
            void Both(string name, int min, int max, Func<CallbackArguments, DynValue> action, bool active = false)
            {
                Method(character, name, min, max, action, active);
                Method(locomotion, name, min, max, action, active);
            }
            Both("getVelocity", 0, 0, args => Vector(script, native.Velocity));
            Both("getLocalVelocity", 0, 0, args => Vector(script, native.LocalVelocity));
            Both("isGrounded", 0, 0, args => DynValue.NewBoolean(native.Grounded));
            Both("isAirborne", 0, 0, args => DynValue.NewBoolean(!native.Grounded));
            Both("isMoving", 0, 0, args => DynValue.NewBoolean(native.Moving));
            Both("isFalling", 0, 0, args => DynValue.NewBoolean(!native.Grounded && Vector3.Dot(native.Velocity, native.Up) < 0));
            Both("getHeight", 0, 0, args => DynValue.NewNumber(native.Height));
            Both("getRadius", 0, 0, args => DynValue.NewNumber(native.Radius));
            Both("getMass", 0, 0, args => DynValue.NewNumber(native.GetComponent<Rigidbody>().mass));
            Both("setMass", 1, 1, args => { var mass = Number(args[1]); if (mass <= 0 || mass > 100000) throw new ScriptRuntimeException("Mass must be positive and at most 100000."); native.GetComponent<Rigidbody>().mass = mass; return DynValue.Nil; }, true);
            Both("addForce", 1, 3, args => { native.AddForce(Force(args[1]), args.Count > 2 ? Integer(args[2], 1, 120) : 1, args.Count < 4 || Boolean(args[3])); return DynValue.Nil; }, true);
            Both("addRelativeForce", 1, 3, args => { native.AddRelativeForce(Force(args[1]), args.Count > 2 ? Integer(args[2], 1, 120) : 1, args.Count < 4 || Boolean(args[3])); return DynValue.Nil; }, true);
            Both("move", 2, 3, args => DynValue.NewBoolean(control.Move(Input(args[1], args[2]), args.Count == 4 && Boolean(args[3]))), true);
            Both("strafe", 1, 1, args => DynValue.NewBoolean(control.Move(Input(args[1], DynValue.NewNumber(0)), false)), true);
            Both("moveTo", 1, 1, args => DynValue.NewBoolean(control.MoveTo(Vector(args[1]))), true);
            Both("getDestination", 0, 0, args => Vector(script, control.Navigation().GetDestination()), true);
            Both("hasArrived", 0, 0, args => DynValue.NewBoolean(control.Navigation().HasArrived), true);
            Both("stop", 0, 0, args => { control.Stop(); return DynValue.Nil; }, true);
            Both("faceDirection", 1, 2, args => DynValue.NewBoolean(control.Face(Vector(args[1]), args.Count == 3 ? Number(args[2]) : 360)), true);
            Both("lookAt", 1, 2, args => DynValue.NewBoolean(control.Face(Vector(args[1]) - record.Entity.Object.transform.position, args.Count == 3 ? Number(args[2]) : 360)), true);
            Both("setGravity", 1, 2, args =>
            {
                var amount = Number(args[1]);
                if (amount < 0 || amount > 10000) throw new ScriptRuntimeException("Gravity out of range.");
                if (args.Count == 3) control.SetRecipeProperty(native, "GravityDirection", args[2]);
                native.GravityAmount = amount; control.RecordProperty(native, "GravityAmount"); return DynValue.Nil;
            }, true);
            Both("setCollisionEnabled", 1, 1, args => { var enabled = Boolean(args[1]); native.DetectHorizontalCollisions = native.DetectVerticalCollisions = native.DetectGround = enabled; foreach (var key in new[] { "DetectHorizontalCollisions", "DetectVerticalCollisions", "DetectGround" }) control.RecordProperty(native, key); return DynValue.Nil; }, true);
            Both("setRootMotionEnabled", 1, 2, args => { var enabled = Boolean(args[1]); var rotation = args.Count == 3 ? Boolean(args[2]) : enabled; native.UseRootMotionPosition = enabled; native.UseRootMotionRotation = rotation; control.RecordProperty(native, "UseRootMotionPosition"); control.RecordProperty(native, "UseRootMotionRotation"); return DynValue.Nil; }, true);
            Both("setMovingPlatform", 1, 1, args => DynValue.NewBoolean(native.SetMovingPlatform(args[1].IsNil() ? null : entities.Resolve(args[1]).Object.transform, true)), true);
            Both("getMovingPlatform", 0, 0, args => native.MovingPlatform == null ? DynValue.Nil : entities.Wrap(native.MovingPlatform.gameObject));
            Both("getRootMotionEnabled", 0, 0, args => DynValue.NewBoolean(native.UseRootMotionPosition));
            Both("getRootMotionRotationEnabled", 0, 0, args => DynValue.NewBoolean(native.UseRootMotionRotation));
            Both("getInputVector", 0, 0, args => { var input = native.InputVector; var value = new Table(script); value.Set("x", DynValue.NewNumber(input.x)); value.Set("y", DynValue.NewNumber(input.y)); return DynValue.NewTable(value); });
            Both("setSpeedMultiplier", 1, 1, args =>
            {
                var ability = control.FindAbility("SpeedChange") as SpeedChange;
                if (ability == null) throw new ScriptRuntimeException("Install SpeedChange before configuring the sprint multiplier.");
                control.SetRecipeProperty(ability, "SpeedChangeMultiplier", args[1]); return DynValue.Nil;
            }, true);
            Both("getProperty", 1, 1, args => CharacterProperties.Get(script, native, String(args[1])));
            Both("setProperty", 2, 2, args => { control.SetRecipeProperty(native, String(args[1]), args[2]); return DynValue.Nil; }, true);
            Both("getProperties", 0, 0, args => CharacterProperties.List(script, native.GetType()));
            Both("setState", 2, 2, args => { StateManager.SetState(record.Entity.Object, String(args[1]), Boolean(args[2])); return DynValue.Nil; }, true);
            Both("setMovementType", 1, 1, args => { control.SetMovement(ResolveMovement(args[1])); return DynValue.Nil; }, true);
            Both("getMovementType", 0, 0, args => Handle(native.ActiveMovementType));
            // Override entity transform shortcuts that would otherwise bypass the UCC simulation.
            Both("setPosition", 1, 1, args => { native.SetPosition(Vector(args[1])); return DynValue.Nil; }, true);
            Both("setRotation", 1, 1, args => { native.SetRotation(Rotation(args[1])); return DynValue.Nil; }, true);
            Method(character, "setLocalPosition", 1, 1, args => { var parent = native.transform.parent; var position = Vector(args[1]); native.SetPosition(parent == null ? position : parent.TransformPoint(position)); return DynValue.Nil; }, true);
            Method(character, "setLocalRotation", 1, 1, args => { var parent = native.transform.parent; var rotation = Rotation(args[1]); native.SetRotation(parent == null ? rotation : parent.rotation * rotation); return DynValue.Nil; }, true);
            Method(character, "translate", 1, 2, args => { var delta = Vector(args[1]); if (args.Count < 3 || !Boolean(args[2])) delta = native.transform.TransformDirection(delta); native.SetPosition(native.transform.position + delta); return DynValue.Nil; }, true);
            Method(character, "rotate", 1, 2, args => { var delta = Quaternion.Euler(Vector(args[1])); native.SetRotation(args.Count == 3 && Boolean(args[2]) ? delta * native.transform.rotation : native.transform.rotation * delta); return DynValue.Nil; }, true);
            Method(character, "setLookTarget", 1, 1, args =>
            {
                var source = native.GetComponent<Opsive.UltimateCharacterController.Character.LocalLookSource>();
                if (source == null) throw new ScriptRuntimeException("Character does not have a local look source.");
                source.Target = args[1].IsNil() ? null : entities.Resolve(args[1]).Object.transform;
                return DynValue.Nil;
            }, true);
            Method(character, "teleport", 1, 2, args => { native.SetPositionAndRotation(Vector(args[1]), args.Count == 3 ? Rotation(args[2]) : native.transform.rotation); return DynValue.Nil; }, true);
            Method(character, "setScale", 1, 1, args => throw new ScriptRuntimeException("Runtime scaling of UCC characters is unsupported; configure the model before assembly."));
            Method(character, "setParent", 1, 2, args => throw new ScriptRuntimeException("Use setMovingPlatform for character platform attachment."));

            Method(abilities, "getAll", 0, 0, args => List(control.Abilities().Where(a => !(a is ScriptMovementAbility))));
            Method(abilities, "get", 1, 2, args => Handle(control.FindAbility(String(args[1]), args.Count == 3 ? Integer(args[2], 1, 128) : 1)));
            Method(abilities, "inspectInstallation", 1, 2, args => control.InspectAbilityInstallation(String(args[1]), args.Count == 3 ? args[2] : DynValue.Nil));
            Method(abilities, "add", 1, 2, args => Handle(control.AddAbility(String(args[1]), args.Count == 3 ? args[2] : DynValue.Nil)), true);
            Method(abilities, "addCustom", 1, 1, args => Handle(control.AddCustom(LuaCapabilityDefinition.Parse("ability", Table(args[1])))), true);
            Method(abilities, "remove", 1, 1, args => { control.RemoveAbility(ResolveAbility(args[1])); return DynValue.Nil; }, true);
            Method(abilities, "reorder", 2, 2, args => { control.Reorder(ResolveAbility(args[1]), Integer(args[2], 1, 128) - 1); return DynValue.Nil; }, true);
            Method(abilities, "start", 1, 1, args => DynValue.NewBoolean(control.StartAbility(ResolveAbility(args[1]))), true);
            Method(abilities, "stop", 1, 2, args => DynValue.NewBoolean(control.StopAbility(ResolveAbility(args[1]), args.Count == 3 && Boolean(args[2]))), true);
            Method(abilities, "stopAll", 0, 0, args => { native.StopAllAbilities(false); return DynValue.Nil; }, true);
            Method(abilities, "isActive", 1, 1, args => DynValue.NewBoolean(ResolveAbility(args[1])?.IsActive == true));
            foreach (var name in new[] { "jump", "crouch", "sprint", "roll", "dodge", "vault", "hang", "crawl", "freeClimb", "ladderClimb", "shortClimb", "interact", "aim", "reload", "use" })
                Method(character, name, 0, 0, args => DynValue.NewBoolean(control.StartAbility(control.FindAbility(name))), true);

            Method(effects, "getAll", 0, 0, args => List(control.Effects()));
            Method(effects, "get", 1, 2, args => Handle(control.FindEffect(String(args[1]), args.Count == 3 ? Integer(args[2], 1, 64) : 1)));
            Method(effects, "add", 1, 2, args => Handle(control.AddEffect(String(args[1]), args.Count == 3 ? args[2] : DynValue.Nil)), true);
            Method(effects, "addAudio", 1, 2, args => AddAudio(args[1], args.Count == 3 ? args[2] : DynValue.Nil), true);
            Method(effects, "addCustom", 1, 1, args => Handle(control.AddCustom(LuaCapabilityDefinition.Parse("effect", Table(args[1])))), true);
            Method(effects, "remove", 1, 1, args => { control.RemoveEffect(ResolveEffect(args[1])); return DynValue.Nil; }, true);
            Method(effects, "start", 1, 1, args => DynValue.NewBoolean(control.StartEffect(ResolveEffect(args[1]))), true);
            Method(effects, "stop", 1, 1, args => DynValue.NewBoolean(control.StopEffect(ResolveEffect(args[1]))), true);
            Method(effects, "isActive", 1, 1, args => DynValue.NewBoolean(ResolveEffect(args[1])?.IsActive == true));
            Method(movementTypes, "getAll", 0, 0, args => List(control.MovementTypes()));
            Method(movementTypes, "get", 1, 1, args => Handle(control.FindMovement(String(args[1]))));
            Method(movementTypes, "add", 1, 1, args => Handle(control.AddMovement(String(args[1]))), true);
            Method(movementTypes, "addCustom", 1, 1, args => Handle(control.AddCustom(LuaCapabilityDefinition.Parse("movement", Table(args[1])))), true);
            Method(movementTypes, "remove", 1, 1, args => { control.RemoveMovement(ResolveMovement(args[1])); return DynValue.Nil; }, true);
            Method(movementTypes, "set", 1, 1, args => { control.SetMovement(ResolveMovement(args[1])); return DynValue.Nil; }, true);
        }

        private DynValue SetAbilityAudio(Ability ability, string slot, DynValue addresses)
        {
            control.CheckMutation();
            if (!record.Entity.Owned || ability.IsActive) throw new ScriptRuntimeException("Stop the ability on an engine-owned character before configuring audio.");
            if (slot != "start" && slot != "stop" && (slot != "airborneJump" || ability is not Jump)) throw new ScriptRuntimeException("Unknown ability audio slot.");
            var list = Table(addresses);
            if (list.MetaTable != null || list.Length > 32 || list.Pairs.Count() != list.Length) throw new ScriptRuntimeException("Expected up to 32 contiguous clip addresses.");
            var stage = record.Entity.Scope.CreateChild("ability-audio-load");
            try
            {
                var loads = Enumerable.Range(1, list.Length).Select(index => assets.Load(String(list.Get(index)), "audio", stage)).ToArray();
                return scheduler.Token(scheduler.CreateOperation(stage, operation =>
                {
                    Horizen.Networking.NetworkAuthority.RequireScriptMutation(record.Entity);
                    control.CheckMutation();
                    if (!control.Contains(ability) || ability.IsActive) throw new InvalidOperationException("Ability changed during audio loading.");
                    foreach (var load in loads)
                    {
                        if (!load.IsDone) return;
                        if (load.Error != null) throw new InvalidOperationException(load.Error);
                    }
                    var leases = loads.Select(load => assets.Resolve(load.Result)).ToArray();
                    var clips = leases.Select(lease => (AudioClip)lease.Value).ToArray();
                    if (clips.Any(clip => clip == null)) throw new InvalidOperationException("Audio clip load failed.");
                    // Keep previously used clips retained through character destruction: a native audio source may still be playing one.
                    foreach (var lease in leases) lease.TransferTo(record.Entity.Scope);
                    var set = new AudioClipSet { AudioClips = clips };
                    if (slot == "start") ability.StartAudioClipSet = set;
                    else if (slot == "stop") ability.StopAudioClipSet = set;
                    else ((Jump)ability).AirborneJumpAudioClipSet = set;
                    control.RecordAudioEdit(ability);
                    operation.Complete(DynValue.True);
                }, stage.Dispose));
            }
            catch { stage.Dispose(); throw; }
        }

        private DynValue AddAudio(DynValue addresses, DynValue options)
        {
            control.CheckMutation();
            var list = Table(addresses);
            if (list.MetaTable != null || list.Length < 1 || list.Length > 32 || list.Pairs.Count() != list.Length) throw new ScriptRuntimeException("Expected 1–32 contiguous audio addresses.");
            // Capture validated scalar options now, rather than reading a mutable Lua table after awaiting.
            CharacterProperties.Prepare(typeof(RuntimeAudioClipEffect), options);
            var copy = new Table(script);
            // Convert original keys without changing their casing.
            if (!options.IsNil()) foreach (var pair in Table(options).Pairs) copy.Set(pair.Key, pair.Value);
            var stage = record.Entity.Scope.CreateChild("character-effect-audio");
            try
            {
                var loads = Enumerable.Range(1, list.Length).Select(index => assets.Load(String(list.Get(index)), "audio", stage)).ToArray();
                return scheduler.Token(scheduler.CreateOperation(stage, operation =>
                {
                    Horizen.Networking.NetworkAuthority.RequireScriptMutation(record.Entity);
                    control.CheckMutation();
                    foreach (var load in loads)
                    {
                        if (!load.IsDone) return;
                        if (load.Error != null) throw new InvalidOperationException(load.Error);
                    }
                    var leases = loads.Select(load => assets.Resolve(load.Result)).ToArray();
                    var effect = control.AddEffect("PlayAudioClip", DynValue.NewTable(copy), leases.Select(lease => (AudioClip)lease.Value).ToArray());
                    var owner = control.EffectResourceScope(effect);
                    foreach (var lease in leases) lease.TransferTo(owner);
                    operation.Complete(Handle(effect));
                }, stage.Dispose));
            }
            catch { stage.Dispose(); throw; }
        }

        private DynValue List(IEnumerable<object> values)
        {
            var list = new Table(script); var i = 0;
            foreach (var value in values) list.Set(++i, Handle(value));
            return DynValue.NewTable(list);
        }

        private T Resolve<T>(DynValue value, Func<string, T> find) where T : class
        {
            if (value.Type == DataType.String) { var result = find(String(value)); if (result is ScriptMovementAbility) throw new ScriptRuntimeException("Use the character movement API."); return result; }
            if (value.Type == DataType.Table)
                foreach (var pair in handles)
                    if (pair.Value.Table == value.Table && pair.Key is T native && control.Contains(native)) return native;
            throw new ScriptRuntimeException("Expected a live native handle belonging to this character.");
        }
        private Ability ResolveAbility(DynValue value) => Resolve(value, name => control.FindAbility(name));
        private Effect ResolveEffect(DynValue value) => Resolve(value, name => control.FindEffect(name));
        private MovementType ResolveMovement(DynValue value) => Resolve(value, control.FindMovement);

        private DynValue Handle(object value)
        {
            if (value == null || value is ScriptMovementAbility) return DynValue.Nil;
            if (handles.TryGetValue(value, out var existing)) return existing;
            // Prune removed objects. Stale closures still reject them by checking membership.
            foreach (var old in handles.Keys.Where(key => !control.Contains(key)).ToArray()) handles.Remove(old);
            var table = new Table(script); var handle = DynValue.NewTable(table); handles.Add(value, handle);
            void Method(string name, int min, int max, Func<CallbackArguments, DynValue> action, bool active = false)
            {
                Bind(table, name, min + 1, max + 1, args =>
                {
                    if (args[0].Type != DataType.Table || args[0].Table != table) throw new ScriptRuntimeException("Incorrect native handle receiver.");
                    if (active) Horizen.Networking.NetworkAuthority.RequireScriptMutation(record.Entity);
                    control.Check(active);
                    if (!control.Contains(value)) throw new ScriptRuntimeException("Native object is no longer installed.");
                    return action(args);
                });
            }
            Method("getType", 0, 0, args => DynValue.NewString(CharacterTypeRegistry.Name(value)));
            Method("getCustomDefinition", 0, 0, args => CharacterControl.CustomDefinition(value)?.ToLua(script) ?? DynValue.Nil);
            Method("getProperties", 0, 0, args => CharacterProperties.List(script, value.GetType()));
            Method("getProperty", 1, 1, args => CharacterProperties.Get(script, value, String(args[1])));
            Method("setProperty", 2, 2, args =>
            {
                if (value is LuaAbility or LuaEffect or LuaMovementType) throw new ScriptRuntimeException("Custom capabilities use immutable configuration; remove and recreate them.");
                if ((value is RuntimeBossStomp or RuntimeAudioClipEffect) && String(args[1]).Equals("StartWhenEnabled", StringComparison.OrdinalIgnoreCase) && Boolean(args[2])) throw new ScriptRuntimeException("Start managed effects explicitly.");
                if (value is Effect effect && String(args[1]).Equals("enabled", StringComparison.OrdinalIgnoreCase) && !Boolean(args[2]) && effect.IsActive) control.StopEffect(effect);
                control.SetRecipeProperty(value, String(args[1]), args[2]); control.Poll(); return DynValue.Nil;
            }, true);
            if (value is LuaAbility customAbility)
            {
                Method("setGate", 1, 1, args => { customAbility.Definition.Gate = Boolean(args[1]); return DynValue.Nil; }, true);
                Method("getGate", 0, 0, args => DynValue.NewBoolean(customAbility.Definition.Gate));
                Method("conditionsMet", 0, 0, args => DynValue.NewBoolean(customAbility.ConditionsMet));
            }
            if (value is Ability ability)
            {
                Method("setAudioClips", 2, 2, args => SetAbilityAudio(ability, String(args[1]), args[2]), true);
                Method("getIndex", 0, 0, args => DynValue.NewNumber(ability.Index + 1));
                Method("isActive", 0, 0, args => DynValue.NewBoolean(ability.IsActive));
                Method("isEnabled", 0, 0, args => DynValue.NewBoolean(ability.Enabled));
                Method("isConcurrent", 0, 0, args => DynValue.NewBoolean(ability.IsConcurrent));
                Method("ignoresPriority", 0, 0, args => DynValue.NewBoolean(ability.IgnorePriority));
                Method("canStart", 0, 0, args => DynValue.NewBoolean(ability.Enabled && ability.CanStartAbility()), true);
                Method("canStop", 0, 1, args => DynValue.NewBoolean(ability.CanStopAbility(args.Count == 2 && Boolean(args[1]))), true);
                Method("start", 0, 0, args => DynValue.NewBoolean(control.StartAbility(ability)), true);
                Method("stop", 0, 1, args => DynValue.NewBoolean(control.StopAbility(ability, args.Count == 2 && Boolean(args[1]))), true);
                Method("setEnabled", 1, 1, args => { ability.Enabled = Boolean(args[1]); return DynValue.Nil; }, true);
            }
            else if (value is Effect effect)
            {
                Method("getIndex", 0, 0, args => DynValue.NewNumber(effect.Index + 1));
                Method("isActive", 0, 0, args => DynValue.NewBoolean(effect.IsActive));
                Method("isEnabled", 0, 0, args => DynValue.NewBoolean(effect.Enabled));
                Method("canStart", 0, 0, args => DynValue.NewBoolean(effect.Enabled && effect.CanStartEffect()), true);
                Method("start", 0, 0, args => DynValue.NewBoolean(control.StartEffect(effect)), true);
                Method("stop", 0, 0, args => DynValue.NewBoolean(control.StopEffect(effect)), true);
                Method("setEnabled", 1, 1, args => { var enabled = Boolean(args[1]); if (!enabled && effect.IsActive) control.StopEffect(effect); effect.Enabled = enabled; control.Poll(); return DynValue.Nil; }, true);
            }
            else if (value is MovementType movement)
            {
                Method("isActive", 0, 0, args => DynValue.NewBoolean(control.Native.ActiveMovementType == movement));
                Method("isFirstPerson", 0, 0, args => DynValue.NewBoolean(movement.FirstPersonPerspective));
                Method("activate", 0, 0, args => { control.SetMovement(movement); return DynValue.Nil; }, true);
            }
            return handle;
        }

        private static int Integer(DynValue value, int minimum, int maximum)
        {
            if (value.Type != DataType.Number || Math.Truncate(value.Number) != value.Number || value.Number < minimum || value.Number > maximum)
                throw new ScriptRuntimeException("Expected integer in range " + minimum + "–" + maximum);
            return (int)value.Number;
        }
        private static Vector2 Input(DynValue x, DynValue y)
        {
            var input = new Vector2(Number(x), Number(y));
            if (Mathf.Abs(input.x) > 1 || Mathf.Abs(input.y) > 1) throw new ScriptRuntimeException("Movement inputs must be between -1 and 1.");
            return input;
        }
        private static Vector3 Force(DynValue value)
        {
            var force = Vector(value);
            if (force.sqrMagnitude > 100000000) throw new ScriptRuntimeException("Force out of range.");
            return force;
        }
    }
}
