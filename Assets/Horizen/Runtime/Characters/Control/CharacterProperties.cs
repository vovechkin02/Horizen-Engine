using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character;
using Opsive.Shared.Utility;
using Opsive.UltimateCharacterController.Utility;
using Opsive.UltimateCharacterController.Character.Abilities;
using Opsive.UltimateCharacterController.Character.Effects;
using Opsive.UltimateCharacterController.Character.MovementTypes;
using UnityEngine;
using Opsive.UltimateCharacterController.Items.Actions.Modules;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters.Control
{
    /// <summary>Cached, bounded property descriptors for native configuration, not general CLR reflection.</summary>
    internal static class CharacterProperties
    {
        private static readonly string[] LocomotionNames = ("UseRootMotionPosition RootMotionSpeedMultiplier MotorAcceleration MotorDamping MotorBackwardsMultiplier PreviousAccelerationInfluence AdjustMotorForceOnSlope MotorSlopeForceUp MotorSlopeForceDown UseRootMotionRotation RootMotionRotationMultiplier MotorRotationSpeed UpAlignmentRotationSpeed UseGravity GravityAmount GravityDirection SkinWidth StickToGround StickToGroundDistance ExternalForceDamping WallFrictionModifier WallBounceModifier GroundFrictionModifier GroundBounceModifier SlopeLimit MaxStepHeight TimeScale DetectHorizontalCollisions DetectVerticalCollisions DetectGround ContinuousCollisionDetection ColliderLayerMask StickToMovingPlatform MovingPlatformSeperationVelocity MovingPlatformDisconnectMovementMultiplier MovingPlatformForceDamping AlignToUpDirection Interpolate").Split(' ');
        private static readonly string[] AbilityNames = ("Enabled StartType StopType InputNames WaitForDoublePressTapTimeout LongPressDuration WaitForLongPressRelease State AbilityIndexParameter AllowPositionalInput AllowRotationalInput UseGravity UseRootMotionPosition UseRootMotionRotation DetectHorizontalCollisions DetectVerticalCollisions DetectGroundCollisions AllowEquippedSlotsMask ImmediateUnequip ReequipSlots MinCeilingJumpHeight GroundedGracePeriod PrevntSlopeLimitJump Force SidewaysForceMultiplier BackwardsForceMultiplier Frames ForceDamping ForceHold ForceDampingHold MaxAirborneJumpCount AirborneJumpForce AirborneJumpFrames VerticalVelocityStopThreshold RecurrenceDelay ResetGravityAccumulation SpeedChangeMultiplier MinSpeedChangeValue MaxSpeedChangeValue SpeedParameter RequireMovement ConcurrentAbility CapsuleColliderHeightAdjustment AllowSpeedChange AllowMovementInAir AutoEnable RotationOverride ArrivedDistance JumpAcrossManualOffMeshLink ObjectDetection DetectLayers UseLookDirection CastOffset ItemStateIndex SlotID ActionID DetectAngleThreshold ObjectID UseLookPosition CastDistance TriggerInteraction SpherecastRadius MoveWithObject AbilityIntData DoubleMovementStart DoubleMovementTimeout RequireAim RequireTarget ForceDirectionInfluence MinimumStartOffset MaximumStartOffset StartMoveTowardsSpeed RelativeHangOffset InPositionShimmyDistance InPositionStateName MoveUpButtonName ShimmyOffset ChangeStateSensitivity HandIKOffset PullUpCastDistance StopHangOnJump StartClimbOffset StartVerticalClimbOffset CrawlActiveStateName TriggerLayerMask TriggerObjectID DetectWallDistance HorizontalStartOffset WallOffset GapOffset MinimumLedgeHeight CanStartGapOffsetCastRadius ActiveGapOffsetCastRadius StartMoveTowardsWallSpeed StopForce StopForceFrames StartFromClimb StartCastDistance RollFallHeight CheckForSlope SwitchToThirdPerson MaxHeight AirborneMoveTowardsSpeed StopClimbOnJump StartHangOffset BottomMountDistance ClimbOffset MoveTowardsSpeed HorizontalEdgeOffset InnerCornerOffset BottomEdgeOffset TopEdgeOffset HandIKCastOffset FootIKCastOffset FootIKOffset BottomDismountOffset TopDismountOffset HeightMultiplier AirborneAutoStart StartOnDeath CameraRotationalForce InterpolationMode CollisionDetectionMode JumpEvent LandEvent StopEvent ManualOffMeshLinkName AbilityMessageText").Split(' ');
        private static readonly string[] EffectNames = ("Enabled StartWhenEnabled Target Force SmoothHorizontalForce VerticalForceProbability FadeOutDuration PositionalFactor RotationalFactor Duration PositionalStompDirection PositionalStrength RotationalStompDirection RotationalStrength RepeatCount RepeatDelay").Split(' ');
        private static readonly string[] ModuleNames = ("Enabled HitscanFireDelay HitscanFireRange Spread FireCount ImpactLayers HitscanTriggerInteraction FireInLookSourceDirection ClipSize ReloadCanCameraZoom ReloadCrosshairsSpread ReloadType AutoReload ProjectileFireVelocityMagnitude ProjectileFiredLayer LayerChangeDelay InheritCharacterVelocity UseLookSourcePosition SphereCenter SphereRadius SingleHit MultiHitFrameCount TriggerInteraction ForwardShieldSensitivity ThrowInLookSourceDirection TrajectoryOffset Velocity RequireGrounded MaxDistance Radius DetectLayers MaxAngle UseLookSource Mode Distance Layers AllowSelfImpact Delay InitialDelay DropOption ContinuousCast MinContinuousUseDuration UseType CastUpdateOnCast Density").Split(' ');
        private static readonly string[] MovementNames = ("LookDirection RotationSpeed AllowFreeMovement").Split(' ');
        private static readonly Dictionary<Type, Dictionary<string, PropertyInfo>> Cache = new Dictionary<Type, Dictionary<string, PropertyInfo>>();

        private static Dictionary<string, PropertyInfo> Descriptors(Type type)
        {
            if (Cache.TryGetValue(type, out var existing)) return existing;
            var result = new Dictionary<string, PropertyInfo>(StringComparer.OrdinalIgnoreCase);
            var names = typeof(UltimateCharacterLocomotion).IsAssignableFrom(type) ? LocomotionNames : typeof(Ability).IsAssignableFrom(type) ? AbilityNames : typeof(Effect).IsAssignableFrom(type) ? EffectNames : typeof(MovementType).IsAssignableFrom(type) ? MovementNames : typeof(ActionModule).IsAssignableFrom(type) ? ModuleNames : Array.Empty<string>();
            foreach (var name in names)
            {
                var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                if (property != null && property.GetIndexParameters().Length == 0 && property.GetMethod?.IsPublic == true && property.SetMethod?.IsPublic == true && Supported(property.PropertyType))
                    result.Add(name, property);
            }
            Cache.Add(type, result);
            return result;
        }

        private static bool Supported(Type type) => type == typeof(float) || type == typeof(int) || type == typeof(bool) || type == typeof(string) || type == typeof(string[]) || type == typeof(Vector2) || type == typeof(Vector3) || type == typeof(MinMaxFloat) || type == typeof(AnimationEventTrigger) || type == typeof(LayerMask) || type.IsEnum;
        private static string Canonical(string name) => name.Equals("gravity", StringComparison.OrdinalIgnoreCase) ? "GravityAmount" : name;
        private static PropertyInfo Resolve(Type type, string name)
        {
            if (!Descriptors(type).TryGetValue(Canonical(name), out var descriptor)) throw new ScriptRuntimeException("Unsupported property: " + name);
            return descriptor;
        }

        internal static DynValue List(Script script, Type type)
        {
            var table = new Table(script);
            var index = 0;
            foreach (var descriptor in Descriptors(type).Values.OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                var item = new Table(script);
                item.Set("name", DynValue.NewString(descriptor.Name));
                item.Set("type", DynValue.NewString(descriptor.PropertyType.Name));
                table.Set(++index, DynValue.NewTable(item));
            }
            return DynValue.NewTable(table);
        }

        internal static DynValue Get(Script script, object owner, string name) => ToLua(script, Resolve(owner.GetType(), name).GetValue(owner));
        internal static void Set(object owner, string name, DynValue value)
        {
            var descriptor = Resolve(owner.GetType(), name);
            descriptor.SetValue(owner, ConvertValue(descriptor, value));
        }

        /// <summary>Validate every supplied property before changing native state.</summary>
        internal static List<(PropertyInfo Property, object Value)> Prepare(Type type, DynValue options)
        {
            var values = new List<(PropertyInfo, object)>();
            if (options.IsNil()) return values;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var table = Table(options);
            if (table.MetaTable != null) throw new ScriptRuntimeException("Expected a plain property table.");
            foreach (var pair in table.Pairs)
            {
                if (values.Count >= 128) throw new ScriptRuntimeException("Too many properties.");
                var descriptor = Resolve(type, String(pair.Key));
                if (!seen.Add(descriptor.Name)) throw new ScriptRuntimeException("Duplicate property: " + descriptor.Name);
                values.Add((descriptor, ConvertValue(descriptor, pair.Value)));
            }
            return values;
        }

        internal static void Apply(object owner, List<(PropertyInfo Property, object Value)> values)
        {
            foreach (var pair in values) pair.Property.SetValue(owner, pair.Value);
        }

        private static object ConvertValue(PropertyInfo descriptor, DynValue value)
        {
            var type = descriptor.PropertyType;
            if (type == typeof(bool)) return Boolean(value);
            if (type == typeof(string))
            {
                if (value.Type != DataType.String || value.String.Length > 512) throw new ScriptRuntimeException("Expected a string (maximum 512 characters).");
                return value.String;
            }
            if (type == typeof(string[]))
            {
                var table = Table(value);
                if (table.MetaTable != null || table.Length > 32 || table.Pairs.Count() != table.Length) throw new ScriptRuntimeException("Expected a contiguous list of at most 32 input bindings.");
                var array = new string[table.Length];
                for (var i = 0; i < array.Length; i++) array[i] = String(table.Get(i + 1));
                return array;
            }
            if (type.IsEnum)
            {
                var name = String(value);
                if (!Enum.GetNames(type).Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new ScriptRuntimeException("Unknown enum value: " + name);
                return Enum.Parse(type, name, true);
            }
            if (type == typeof(AnimationEventTrigger))
            {
                var table = Table(value);
                var wait = Boolean(table.Get("waitForAnimationEvent"));
                var duration = Number(table.Get("duration"));
                if (duration < 0 || duration > 3600) throw new ScriptRuntimeException("Animation event duration must be 0–3600 seconds.");
                return new AnimationEventTrigger(wait, duration);
            }
            if (type == typeof(MinMaxFloat))
            {
                var table = Table(value); var min = Number(table.Get("min")); var max = Number(table.Get("max"));
                if (min < 0 || max < min || max > 1000) throw new ScriptRuntimeException("Expected a nonnegative strength range up to 1000.");
                return new MinMaxFloat(min, max);
            }
            if (type == typeof(Vector2)) { var table = Table(value); return new Vector2(Number(table.Get("x")), Number(table.Get("y"))); }
            if (type == typeof(Vector3))
            {
                var vector = Vector(value);
                if (vector.sqrMagnitude > 100000000f) throw new ScriptRuntimeException("Vector is out of range.");
                if (descriptor.Name == "GravityDirection")
                {
                    if (vector.sqrMagnitude < 0.000001f) throw new ScriptRuntimeException("Gravity direction must be nonzero.");
                    return vector.normalized;
                }
                return vector;
            }
            if (type == typeof(int) || type == typeof(LayerMask))
            {
                if (value.Type != DataType.Number || double.IsNaN(value.Number) || value.Number < int.MinValue || value.Number > int.MaxValue || Math.Truncate(value.Number) != value.Number) throw new ScriptRuntimeException("Expected a 32-bit integer.");
                var integer = (int)value.Number;
                if (descriptor.Name.EndsWith("Frames", StringComparison.Ordinal) && (integer < 1 || integer > 120)) throw new ScriptRuntimeException("Frames must be 1–120.");
                if (descriptor.Name == "RepeatCount" && (integer < -1 || integer > 10000)) throw new ScriptRuntimeException("Repeat count must be -1–10000.");
                if (descriptor.Name == "Density" && (integer < 1 || integer > 8)) throw new ScriptRuntimeException("Hitbox density must be 1–8.");
                if (descriptor.Name == "FireCount" && (integer < 1 || integer > 128)) throw new ScriptRuntimeException("Fire count must be 1–128.");
                if (descriptor.Name == "MaxAirborneJumpCount" && (integer < 0 || integer > 100)) throw new ScriptRuntimeException("Jump count must be 0–100.");
                if (type == typeof(LayerMask)) return (LayerMask)integer;
                return integer;
            }
            var number = Number(value);
            if (Mathf.Abs(number) > 10000f) throw new ScriptRuntimeException("Property value is out of range.");
            switch (descriptor.Name)
            {
                case "ProjectileFireVelocityMagnitude": case "SphereRadius": case "Radius": case "Distance": case "MaxDistance": case "HitscanFireRange": if (number < 0.01f) throw new ScriptRuntimeException("Range must be positive."); break;
                case "MinContinuousUseDuration": if (number < 0.01f || number > 60) throw new ScriptRuntimeException("Cast duration must be 0.01–60 seconds."); break;
                case "Spread": if (number < 0 || number > 180) throw new ScriptRuntimeException("Spread must be 0–180."); break;
                case "RepeatDelay": if (number < 0.01f) throw new ScriptRuntimeException("Repeat delay must be at least 0.01 seconds."); break;
                case "LayerChangeDelay": case "Delay": case "InitialDelay": case "HitscanFireDelay": if (number < 0) throw new ScriptRuntimeException("Delay must be nonnegative."); break;
                case "SlopeLimit": if (number < 0 || number > 90) throw new ScriptRuntimeException("Slope limit must be 0–90."); break;
                case "TimeScale": if (number < 0 || number > 10) throw new ScriptRuntimeException("Time scale must be 0–10."); break;
                case "GravityAmount": case "MotorDamping": case "ExternalForceDamping": case "RootMotionSpeedMultiplier": case "RootMotionRotationMultiplier": case "SpeedChangeMultiplier": case "SkinWidth": case "MaxStepHeight": case "Duration": case "FadeOutDuration": case "ArrivedDistance":
                    if (number < 0) throw new ScriptRuntimeException("Expected a nonnegative value."); break;
                case "VerticalForceProbability": case "PreviousAccelerationInfluence":
                    if (number < 0 || number > 1) throw new ScriptRuntimeException("Expected a value between 0 and 1."); break;
            }
            return number;
        }

        private static DynValue ToLua(Script script, object value)
        {
            if (value == null) return DynValue.Nil;
            if (value is bool boolean) return DynValue.NewBoolean(boolean);
            if (value is float number) return DynValue.NewNumber(number);
            if (value is int integer) return DynValue.NewNumber(integer);
            if (value is LayerMask mask) return DynValue.NewNumber(mask.value);
            if (value is string text) return DynValue.NewString(text);
            if (value is Enum enumeration) return DynValue.NewString(enumeration.ToString());
            if (value is AnimationEventTrigger trigger)
            {
                var result = new Table(script);
                result.Set("waitForAnimationEvent", DynValue.NewBoolean(trigger.WaitForAnimationEvent));
                result.Set("duration", DynValue.NewNumber(trigger.Duration));
                return DynValue.NewTable(result);
            }
            if (value is MinMaxFloat range)
            {
                float Read(string name)
                {
                    var type = typeof(MinMaxFloat);
                    foreach (var member in new[] { name + "Value", name, "m_" + name + "Value", "m_" + name })
                    {
                        var property = type.GetProperty(member, BindingFlags.Public | BindingFlags.Instance);
                        if (property?.PropertyType == typeof(float)) return (float)property.GetValue(range);
                        var field = type.GetField(member, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                        if (field?.FieldType == typeof(float)) return (float)field.GetValue(range);
                    }
                    throw new ScriptRuntimeException("Installed UCC strength range is not readable.");
                }
                var result = new Table(script); result.Set("min", DynValue.NewNumber(Read("Min"))); result.Set("max", DynValue.NewNumber(Read("Max"))); return DynValue.NewTable(result);
            }
            if (value is Vector3 vector) return Vector(script, vector);
            if (value is Vector2 pair)
            {
                var table = new Table(script); table.Set("x", DynValue.NewNumber(pair.x)); table.Set("y", DynValue.NewNumber(pair.y)); return DynValue.NewTable(table);
            }
            if (value is string[] strings)
            {
                var table = new Table(script); for (var i = 0; i < strings.Length; i++) table.Set(i + 1, DynValue.NewString(strings[i] ?? "")); return DynValue.NewTable(table);
            }
            throw new ScriptRuntimeException("Unsupported property value.");
        }
    }
}
