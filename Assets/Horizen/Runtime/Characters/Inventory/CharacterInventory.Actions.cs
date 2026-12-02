using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Assets;
using Horizen.Characters.Control;
using Horizen.Lifetimes;
using Horizen.Networking;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Inventory;
using Opsive.UltimateCharacterController.Items;
using Opsive.UltimateCharacterController.Items.Actions;
using Opsive.UltimateCharacterController.Items.Actions.Impact;
using Opsive.UltimateCharacterController.Items.Actions.Modules;
using Opsive.UltimateCharacterController.Items.Actions.Modules.Magic;
using Opsive.UltimateCharacterController.Items.Actions.Modules.Magic.CastEffects;
using Opsive.UltimateCharacterController.Items.Actions.Modules.Melee;
using Opsive.UltimateCharacterController.Items.Actions.Modules.Shootable;
using Opsive.UltimateCharacterController.Objects;
using Opsive.UltimateCharacterController.Utility;
using Opsive.UltimateCharacterController.Utility.Builders;
using UnityEngine;
using Throwable = Opsive.UltimateCharacterController.Items.Actions.Modules.Throwable;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters.Inventory
{
    internal sealed partial class CharacterInventory
    {
        /// <summary>Construction-time native action configuration, validated before publishing the item.</summary>
        private sealed class ActionDefinition
        {
            internal ItemBuilder.ActionType Type;
            internal string Name, ProjectileAddress, Point;
            internal PhysicsCast.CastMode MagicMode = PhysicsCast.CastMode.Raycast;
            internal int? MagicMaxHits;
            internal int? MagicLayers;
            internal QueryTriggerInteraction? MagicTrigger;
            internal float? ExpectedFuse;
            internal ItemType Ammo;
            internal int ClipSize, HitboxDensity;
            internal string[] HitboxPaths;
            internal ItemAmmo.DropOptions? AmmoDrop;
            internal float? AttributeMax, AttributeValue;
            internal bool ContinuousCast;
            internal float MinCastDuration;
            internal float Damage, Range, Spread, UseRate, Radius, Speed, Absorption;
            internal Vector3 Offset, ThrowVelocity;
            internal bool Automatic, Timed, RequireAim, AbsorbExplosions, SingleHit;
            internal LuaOperation ProjectileLoad;
            internal readonly List<ModulePatch> Modules = new List<ModulePatch>();
        }

        private sealed class ModulePatch
        {
            internal string Group, Type;
            internal int Index;
            internal DynValue Properties;
        }

        private static void Keys(Table table, params string[] allowed)
        {
            if (table.MetaTable != null) throw new ArgumentException("Expected a plain item configuration table.");
            foreach (var pair in table.Pairs)
                if (pair.Key.Type != DataType.String || !allowed.Contains(pair.Key.String, StringComparer.Ordinal))
                    throw new ArgumentException("Unknown item configuration field.");
        }

        private ActionDefinition[] ParseActions(DynValue value, string model)
        {
            if (value.IsNil()) return Array.Empty<ActionDefinition>();
            var list = Table(value);
            if (list.MetaTable != null || list.Length > 8 || list.Pairs.Count() != list.Length) throw new ScriptRuntimeException("Expected a contiguous list of at most eight item actions.");
            var result = new ActionDefinition[list.Length];
            var names = new HashSet<string>(StringComparer.Ordinal);
            var hasAttributes = false;
            for (var i = 0; i < result.Length; i++)
            {
                var options = Table(list.Get(i + 1));
                Keys(options, "type", "name", "useRate", "timed", "automatic", "ammo", "clipSize", "damage", "range", "spread", "projectile", "speed", "point", "radius", "offset", "velocity", "absorption", "requireAim", "absorbExplosions", "singleHit", "modules", "ammoDrop", "hitboxes", "hitboxDensity", "continuousCast", "minCastDuration", "attributeMax", "attributeValue", "magicMode", "magicMaxHits", "magicLayers", "magicTrigger", "expectedFuse");
                var type = String(options.Get("type"));
                if (!Enum.TryParse<ItemBuilder.ActionType>(type, true, out var kind) || !Enum.IsDefined(typeof(ItemBuilder.ActionType), kind) || !Enum.GetNames(typeof(ItemBuilder.ActionType)).Any(name => name.Equals(type, StringComparison.OrdinalIgnoreCase))) throw new ScriptRuntimeException("Unknown item action type.");
                if (kind != ItemBuilder.ActionType.Shootable && kind != ItemBuilder.ActionType.Melee && kind != ItemBuilder.ActionType.Shield && kind != ItemBuilder.ActionType.Magic && kind != ItemBuilder.ActionType.Throwable && kind != ItemBuilder.ActionType.Usable)
                    throw new ScriptRuntimeException("Unsupported item action type.");
                if (model == null) throw new ScriptRuntimeException("Dynamic actions require a visual model and matching native item slot.");
                if (kind == ItemBuilder.ActionType.Shield || kind == ItemBuilder.ActionType.Usable)
                {
                    if (hasAttributes) throw new ArgumentException("Only one shield or battery-powered action may own the item's AttributeManager.");
                    hasAttributes = true;
                }
                var config = new ActionDefinition
                {
                    Type = kind, Name = options.Get("name").IsNil() ? kind.ToString() : String(options.Get("name")),
                    UseRate = options.Get("useRate").IsNil() ? 0.2f : Bounded(options.Get("useRate"), 0.01f, 3600),
                    Timed = options.Get("timed").IsNil() || Boolean(options.Get("timed")),
                    Automatic = !options.Get("automatic").IsNil() && Boolean(options.Get("automatic")),
                    Damage = options.Get("damage").IsNil() ? 10 : Bounded(options.Get("damage"), 0, 1000000),
                    Range = options.Get("range").IsNil() ? 100 : Bounded(options.Get("range"), 0.1f, 10000),
                    Spread = options.Get("spread").IsNil() ? 0 : Bounded(options.Get("spread"), 0, 180),
                    Radius = options.Get("radius").IsNil() ? 1 : Bounded(options.Get("radius"), 0.01f, 100),
                    Speed = options.Get("speed").IsNil() ? 30 : Bounded(options.Get("speed"), 0.01f, 1000),
                    Absorption = options.Get("absorption").IsNil() ? 1 : Bounded(options.Get("absorption"), 0, 1),
                    Offset = options.Get("offset").IsNil() ? new Vector3(0, 1, 1) : Vector(options.Get("offset")),
                    ThrowVelocity = options.Get("velocity").IsNil() ? new Vector3(0, 3, 10) : Vector(options.Get("velocity")),
                    Point = options.Get("point").IsNil() ? null : String(options.Get("point")),
                    ProjectileAddress = options.Get("projectile").IsNil() ? null : String(options.Get("projectile")),
                    RequireAim = !options.Get("requireAim").IsNil() && Boolean(options.Get("requireAim")),
                    AbsorbExplosions = !options.Get("absorbExplosions").IsNil() && Boolean(options.Get("absorbExplosions")),
                    SingleHit = options.Get("singleHit").IsNil() || Boolean(options.Get("singleHit"))
                };
                if (new[] { "magicMode", "magicMaxHits", "magicLayers", "magicTrigger" }.Any(key => !options.Get(key).IsNil()))
                {
                    if (kind != ItemBuilder.ActionType.Magic) throw new ArgumentException("Magic cast geometry options require a magic action.");
                    if (!options.Get("magicMode").IsNil())
                    {
                        var mode = String(options.Get("magicMode"));
                        if (mode != "Raycast" && mode != "SphereCast" && mode != "OverlapSphere") throw new ArgumentException("Unsupported native magic cast mode.");
                        if (!Enum.TryParse(mode, out config.MagicMode)) throw new ArgumentException("Native magic cast mode unavailable.");
                    }
                    if (!options.Get("magicMaxHits").IsNil()) config.MagicMaxHits = Integer(options.Get("magicMaxHits"), 1, 128);
                    if (!options.Get("magicLayers").IsNil()) config.MagicLayers = Integer(options.Get("magicLayers"), int.MinValue, int.MaxValue);
                    if (!options.Get("magicTrigger").IsNil())
                    {
                        var trigger = String(options.Get("magicTrigger"));
                        if (!Enum.GetNames(typeof(QueryTriggerInteraction)).Contains(trigger)) throw new ArgumentException("Invalid magic trigger interaction.");
                        config.MagicTrigger = (QueryTriggerInteraction)Enum.Parse(typeof(QueryTriggerInteraction), trigger);
                    }
                }
                if (!options.Get("expectedFuse").IsNil())
                {
                    if (kind != ItemBuilder.ActionType.Throwable || config.ProjectileAddress == null) throw new ArgumentException("Expected fuse requires an authored native grenade projectile.");
                    config.ExpectedFuse = Bounded(options.Get("expectedFuse"), 0.01f, 600);
                }
                var drop = options.Get("ammoDrop");
                if (!drop.IsNil())
                {
                    if (kind != ItemBuilder.ActionType.Shootable || !Enum.TryParse<ItemAmmo.DropOptions>(String(drop), false, out var policy) || !Enum.GetNames(typeof(ItemAmmo.DropOptions)).Contains(String(drop)))
                        throw new ArgumentException("Invalid shootable ammo drop policy.");
                    config.AmmoDrop = policy;
                }
                var hitboxes = options.Get("hitboxes");
                if (!hitboxes.IsNil())
                {
                    if (kind != ItemBuilder.ActionType.Melee) throw new ArgumentException("Hitboxes require a melee action.");
                    var paths = Table(hitboxes);
                    if (paths.MetaTable != null || paths.Length < 1 || paths.Length > 16 || paths.Pairs.Count() != paths.Length)
                        throw new ArgumentException("Expected 1–16 melee hitbox paths.");
                    config.HitboxPaths = Enumerable.Range(1, paths.Length).Select(index => String(paths.Get(index))).ToArray();
                    if (config.HitboxPaths.Distinct(StringComparer.Ordinal).Count() != config.HitboxPaths.Length) throw new ArgumentException("Duplicate hitbox path.");
                    config.HitboxDensity = options.Get("hitboxDensity").IsNil() ? 2 : Integer(options.Get("hitboxDensity"), 1, 8);
                }
                else if (!options.Get("hitboxDensity").IsNil()) throw new ArgumentException("Hitbox density requires hitboxes.");
                if (!options.Get("continuousCast").IsNil() || !options.Get("minCastDuration").IsNil())
                {
                    if (kind != ItemBuilder.ActionType.Magic) throw new ArgumentException("Continuous cast options require magic.");
                    config.ContinuousCast = Boolean(options.Get("continuousCast"));
                    config.MinCastDuration = options.Get("minCastDuration").IsNil() ? 0.1f : Bounded(options.Get("minCastDuration"), 0.01f, 60);
                }
                if (!options.Get("attributeMax").IsNil() || !options.Get("attributeValue").IsNil())
                {
                    if (kind != ItemBuilder.ActionType.Shield && kind != ItemBuilder.ActionType.Usable) throw new ArgumentException("Item attributes require shield or usable actions.");
                    config.AttributeMax = Bounded(options.Get("attributeMax"), 0.01f, 1000000);
                    config.AttributeValue = options.Get("attributeValue").IsNil() ? config.AttributeMax.Value : Bounded(options.Get("attributeValue"), 0.01f, config.AttributeMax.Value);
                }
                if (!names.Add(config.Name)) throw new ArgumentException("Duplicate action name.");
                if (kind == ItemBuilder.ActionType.Shootable)
                {
                    config.Ammo = Resolve(options.Get("ammo"));
                    if (HasIdentifiedItems(config.Ammo)) throw new ArgumentException("Physical equipment cannot be used as ammunition.");
                    config.ClipSize = options.Get("clipSize").IsNil() ? 30 : Integer(options.Get("clipSize"), 1, 1000);
                }
                else if (!options.Get("ammo").IsNil() || !options.Get("clipSize").IsNil()) throw new ArgumentException("Ammo and clipSize are only valid for shootable actions; throwable actions consume their own item quantity.");
                if (kind == ItemBuilder.ActionType.Throwable && config.ProjectileAddress == null) throw new ArgumentException("Throwable actions require a native projectile prefab address.");
                if (config.ProjectileAddress != null && kind != ItemBuilder.ActionType.Shootable && kind != ItemBuilder.ActionType.Throwable) throw new ArgumentException("Projectile assets are supported by shootable and throwable actions.");
                if (kind == ItemBuilder.ActionType.Shield && record.Locomotion.GetAbility<Opsive.UltimateCharacterController.Character.Abilities.Items.Block>() == null)
                    throw new ArgumentException("Install the native Block ability before building a shield.");
                if (!options.Get("modules").IsNil())
                {
                    var modules = Table(options.Get("modules"));
                    if (modules.MetaTable != null || modules.Length > 32 || modules.Pairs.Count() != modules.Length) throw new ArgumentException("Expected up to 32 module patches.");
                    for (var j = 1; j <= modules.Length; j++)
                    {
                        var patch = Table(modules.Get(j)); Keys(patch, "group", "index", "properties", "type");
                        config.Modules.Add(new ModulePatch { Group = String(patch.Get("group")), Type = patch.Get("type").IsNil() ? null : String(patch.Get("type")), Index = Integer(patch.Get("index"), 0, 127), Properties = Horizen.Networking.Scripting.NetworkWireCodec.Copy(script, patch.Get("properties")) });
                    }
                }
                result[i] = config;
            }
            return result;
        }

        private static void SetPoints(System.Action<Transform> setFirst, System.Action<Transform> setThird, Transform first, Transform third)
        {
            setFirst(first != null ? first : third);
            setThird(third != null ? third : first);
        }

        private static Transform Point(Transform visual, string path)
        {
            if (visual == null) return null;
            if (path == null) return visual.Find("FirePoint") ?? visual;
            return path == "." ? visual : visual.Find(path) ?? throw new ArgumentException("Missing item action point: " + path);
        }

        private void ConfigureActions(GameObject item, ActionDefinition[] actions)
        {
            Transform first = null;
#if FIRST_PERSON_CONTROLLER
            first = item.GetComponent<Opsive.UltimateCharacterController.FirstPersonController.Items.FirstPersonPerspectiveItem>()?.VisibleItem?.transform;
#endif
            var third = item.GetComponent<Opsive.UltimateCharacterController.ThirdPersonController.Items.ThirdPersonPerspectiveItem>()?.Object?.transform;
            for (var i = 0; i < actions.Length; i++)
            {
                var config = actions[i];
                var firstPoint = Point(first, config.Point);
                var thirdPoint = Point(third, config.Point);
                var projectile = config.ProjectileLoad == null ? null : (GameObject)assets.Resolve(config.ProjectileLoad.Result).Value;
                var action = ItemBuilder.AddAction(item, config.Type, config.Name) ?? throw new InvalidOperationException("Native action builder failed.");
                // MagicAction's vendor builder does not assign an ID. Always assign the validated list index.
                action.ID = i;
                if (action is UsableAction usable)
                {
                    usable.UseRate = config.UseRate;
                    if (config.Timed) { usable.UseEvent.WaitForAnimationEvent = false; usable.UseCompleteEvent.WaitForAnimationEvent = false; }
                }
                if (action is ShootableAction shootable)
                {
                    var ammo = (Opsive.UltimateCharacterController.Items.Actions.Modules.Shootable.ItemAmmo)shootable.AmmoModuleGroup.GetModuleAt(0);
                    ammo.AmmoItemDefinition = config.Ammo;
                    if (config.AmmoDrop.HasValue) ammo.DropOption = config.AmmoDrop.Value;
                    shootable.ClipModuleGroup.GetModuleAt(0).ClipSize = config.ClipSize;
                    if (projectile == null)
                    {
                        var shooter = (HitscanShooter)shootable.ShooterModuleGroup.GetModuleAt(0);
                        shooter.HitscanFireRange = config.Range; shooter.Spread = config.Spread; shooter.FireInLookSourceDirection = true;
                        SetPoints(value => shooter.FirePointLocation.SetFirstPersonValue(value), value => shooter.FirePointLocation.SetThirdPersonValue(value), firstPoint, thirdPoint);
                    }
                    else
                    {
                        var shooter = new ProjectileShooter { ProjectileFireVelocityMagnitude = config.Speed, Spread = config.Spread, FireInLookSourceDirection = true };
                        shootable.ShooterModuleGroup = new ActionModuleGroup<ShootableShooterModule>();
                        shootable.ShooterModuleGroup.AddModule(shooter, item);
                        SetPoints(value => shooter.FirePointLocation.SetFirstPersonValue(value), value => shooter.FirePointLocation.SetThirdPersonValue(value), firstPoint, thirdPoint);
                        shootable.ProjectileModuleGroup = new ActionModuleGroup<ShootableProjectileModule>();
                        shootable.ProjectileModuleGroup.AddModule(new Opsive.UltimateCharacterController.Items.Actions.Modules.Shootable.SpawnProjectile { Projectile = projectile }, item);
                    }
                    foreach (var module in shootable.FireEffectsModuleGroup.BaseModules) module.SetEnabledWithoutNotify(false);
                    ((GenericShootableImpactModule)shootable.ImpactModuleGroup.GetModuleAt(0)).ImpactActions = DamageGroup(config.Damage);
                    if (!config.Automatic)
                    {
                        shootable.TriggerActionModuleGroup = new ActionModuleGroup<TriggerModule>();
                        shootable.TriggerActionModuleGroup.AddModule(new Simple(), item);
                    }
                    if (config.Timed && shootable.ReloaderModuleGroup.GetModuleAt(0) is GenericReloader reloader)
                    {
                        reloader.ReloadEvent.WaitForAnimationEvent = false; reloader.ReloadCompleteEvent.WaitForAnimationEvent = false;
                    }
                }
                else if (action is MeleeAction melee)
                {
                    melee.CollisionModuleGroup = new ActionModuleGroup<MeleeCollisionModule>();
                    if (config.HitboxPaths == null)
                        melee.CollisionModuleGroup.AddModule(new SphereOverlapCollision { SphereCenter = config.Offset, SphereRadius = config.Radius }, item);
                    else
                    {
                        var collision = new RecipeHitboxCollision();
                        collision.Configure(ResolveHitboxes(first, config.HitboxPaths), ResolveHitboxes(third, config.HitboxPaths), config.HitboxDensity);
                        melee.CollisionModuleGroup.AddModule(collision, item);
                    }
                    ((SimpleAttack)melee.AttackModuleGroup.GetModuleAt(0)).SingleHit = config.SingleHit;
                    ((GenericMeleeImpactModule)melee.ImpactModuleGroup.GetModuleAt(0)).ImpactActions = DamageGroup(config.Damage);
                    if (!config.Automatic)
                    {
                        melee.TriggerActionModuleGroup = new ActionModuleGroup<TriggerModule>();
                        melee.TriggerActionModuleGroup.AddModule(new Simple(), item);
                    }
                }
                else if (action is ThrowableAction throwable)
                {
                    var thrower = (Throwable.ProjectileThrower)throwable.ThrowerModuleGroup.GetModuleAt(0);
                    thrower.Velocity = config.ThrowVelocity; thrower.ThrowInLookSourceDirection = true;
                    SetPoints(value => thrower.ThrowLocation.SetFirstPersonValue(value), value => thrower.ThrowLocation.SetThirdPersonValue(value), firstPoint, thirdPoint);
                    SetPoints(value => thrower.TrajectoryLocation.SetFirstPersonValue(value), value => thrower.TrajectoryLocation.SetThirdPersonValue(value), firstPoint, thirdPoint);
                    var spawn = (Throwable.SpawnProjectile)throwable.ProjectileModuleGroup.GetModuleAt(0);
                    spawn.ThrownObject = projectile;
                    if (config.Timed) spawn.ActivateThrowableObjectEvent = new AnimationEventTrigger(false, 0);
                    ((Throwable.GenericThrowableImpactModule)throwable.ImpactModuleGroup.GetModuleAt(0)).ImpactActions = DamageGroup(config.Damage);
                    // No trajectory renderer is required by a generated item.
                    foreach (var module in throwable.ExtraModuleGroup.BaseModules)
                        if (module.GetType().Name == "ThrowableVisualizeTrajectory") module.SetEnabledWithoutNotify(false);
                }
                else if (action is MagicAction magic)
                {
                    magic.TriggerActionModuleGroup = new ActionModuleGroup<TriggerModule>();
                    magic.TriggerActionModuleGroup.AddModule(new Simple(), item);
                    var caster = new SimpleCaster { MaxDistance = config.Range, UseLookSource = true, RequireGrounded = false };
                    if (config.ContinuousCast)
                    {
                        caster.UseType = SimpleCaster.CastUseType.Continuous;
                        caster.ContinuousCast = true;
                        caster.MinContinuousUseDuration = config.MinCastDuration;
                    }
                    magic.CasterModuleGroup = new ActionModuleGroup<MagicCasterModule>();
                    magic.CasterModuleGroup.AddModule(caster, item);
                    SetPoints(value => caster.PerspectiveCastOrigin.SetFirstPersonValue(value), value => caster.PerspectiveCastOrigin.SetThirdPersonValue(value), firstPoint, thirdPoint);
                    magic.CastEffectsModuleGroup = new ActionModuleGroup<MagicCastEffectModule>();
                    var cast = new PhysicsCast { Mode = config.MagicMode, Distance = config.Range, Radius = config.Radius, UseLookSourcePosition = true, AllowSelfImpact = false };
                    if (config.MagicLayers.HasValue) cast.Layers = config.MagicLayers.Value;
                    if (config.MagicMaxHits.HasValue) cast.MaxCollisionCount = config.MagicMaxHits.Value;
                    if (config.MagicTrigger.HasValue) cast.TriggerInteraction = config.MagicTrigger.Value;
                    magic.CastEffectsModuleGroup.AddModule(cast, item);
                    magic.ImpactModuleGroup = new ActionModuleGroup<MagicImpactModule>();
                    magic.ImpactModuleGroup.AddModule(new GenericMagicImpactModule { ImpactActions = DamageGroup(config.Damage) }, item);
                }
                else if (action is ShieldAction shield)
                {
                    shield.AbsorptionFactor = config.Absorption; shield.RequireAim = config.RequireAim; shield.AbsorbExplosions = config.AbsorbExplosions;
                    if (config.Timed) shield.ImpactCompleteEvent.WaitForAnimationEvent = false;
                }
                // Native groups assign their own IDs at initialization. Assign the generated modules
                // stable IDs within each group before initialization so Lua can address them.
                var groups = new List<ActionModuleGroupBase>();
                action.GetAllModuleGroups(groups);
                foreach (var group in groups)
                {
                    var modules = group?.BaseModules;
                    if (modules == null) continue;
                    for (var moduleIndex = 0; moduleIndex < modules.Count; moduleIndex++)
                    {
                        var module = modules[moduleIndex];
                        if (module != null) module.ID = moduleIndex;
                    }
                }
                foreach (var patch in config.Modules)
                {
                    var group = groups.SingleOrDefault(g => g != null && g.GetModuleType().Name == patch.Group) ?? throw new ArgumentException("Unknown or ambiguous module group: " + patch.Group);
                    if (group.BaseModules == null || patch.Index >= group.BaseModules.Count || group.BaseModules[patch.Index] == null) throw new ArgumentException("Unknown module index.");
                    var module = group.BaseModules[patch.Index];
                    if (patch.Type != null && module.GetType().Name != patch.Type && module.GetType().FullName != patch.Type) throw new ArgumentException("Native module type changed at the requested position.");
                    ApplyModuleProperties(module, patch.Properties);
                }
            }
        }

        private static void ConfigureItemAttributes(GameObject item, ActionDefinition[] actions)
        {
            foreach (var config in actions)
            {
                if (config.AttributeMax.HasValue)
                {
                    var attributes = item.GetComponent<Opsive.UltimateCharacterController.Traits.AttributeManager>();
                    var attribute = attributes?.Attributes.SingleOrDefault(value => value != null && value.Name == (config.Type == ItemBuilder.ActionType.Shield ? "Durability" : "Battery"))
                        ?? throw new InvalidOperationException("Builder did not create the expected native item attribute.");
                    attribute.MinValue = 0;
                    attribute.MaxValue = config.AttributeMax.Value;
                    attribute.Value = config.AttributeValue.Value;
                }
            }
        }

        private static MeleeHitbox[] ResolveHitboxes(Transform visual, string[] paths)
        {
            if (visual == null) return Array.Empty<MeleeHitbox>();
            var hitboxes = new MeleeHitbox[paths.Length];
            var seen = new HashSet<Collider>();
            for (var i = 0; i < paths.Length; i++)
            {
                var mount = Point(visual, paths[i]);
                var colliders = mount.GetComponents<Collider>();
                if (colliders.Length != 1 || !(colliders[0] is BoxCollider || colliders[0] is SphereCollider || colliders[0] is CapsuleCollider) || !seen.Add(colliders[0]))
                    throw new ArgumentException("A melee hitbox path must select exactly one distinct box, sphere or capsule collider on the cloned visual.");
                hitboxes[i] = new MeleeHitbox(colliders[0]);
            }
            return hitboxes;
        }

        private static ImpactActionGroup DamageGroup(float damage) => new ImpactActionGroup(new SimpleDamage(false) { DamageAmount = damage });

        internal static IEnumerable<SimpleDamage> DamageEffects(CharacterItemAction action)
        {
            var groups = new List<ActionModuleGroupBase>(); action.GetAllModuleGroups(groups);
            foreach (var group in groups)
                if (group != null)
                    foreach (var module in group.BaseModules)
                    {
                        var impacts = module switch
                        {
                            GenericShootableImpactModule shootable => shootable.ImpactActions,
                            GenericMeleeImpactModule melee => melee.ImpactActions,
                            Throwable.GenericThrowableImpactModule throwable => throwable.ImpactActions,
                            GenericMagicImpactModule magic => magic.ImpactActions,
                            _ => null
                        };
                        if (impacts?.ImpactActions != null)
                            foreach (var damage in impacts.ImpactActions.OfType<SimpleDamage>()) yield return damage;
                    }
        }

        private static void ApplyModuleProperties(ActionModule module, DynValue properties)
        {
            var changes = CharacterProperties.Prepare(module.GetType(), properties);
            if (changes.Any(change => change.Property.Name == "Enabled" || change.Property.Name == "ClipSize")) throw new ArgumentException("Module availability and magazine capacity must be configured through the construction recipe.");
            var previous = changes.Select(change => (change.Property, change.Property.GetValue(module))).ToList();
            try { CharacterProperties.Apply(module, changes); }
            catch { CharacterProperties.Apply(module, previous); throw; }
        }

        private CharacterItemAction OwnedAction(DynValue definition, DynValue slot, DynValue action) =>
            native.GetCharacterItem(Resolve(definition), Slot(slot))?.GetItemAction(Integer(action, 0, 127)) ?? throw new ScriptRuntimeException("No such owned item action.");

        private DynValue ActionsSnapshot(CharacterItem item)
        {
            if (item == null) throw new ScriptRuntimeException("No such owned item.");
            var list = new Table(script); var index = 0;
            foreach (var action in item.ItemActions ?? Array.Empty<CharacterItemAction>())
                if (action != null) list.Set(++index, ActionSnapshot(action));
            return DynValue.NewTable(list);
        }
    }
}
