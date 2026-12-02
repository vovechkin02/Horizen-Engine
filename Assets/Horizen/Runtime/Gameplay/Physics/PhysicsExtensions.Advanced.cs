using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Presentation;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Gameplay.Physics
{
    internal sealed partial class PhysicsExtensions
    {
        private readonly Dictionary<Component, ResourceScope> materials = new Dictionary<Component, ResourceScope>();

        private void RegisterAdvanced(Table physics, Table physics2D)
        {
            Bind(physics, "addMeshCollider", 2, 2, a => MeshColliderFromGeometry(entities.Resolve(a[0]), Table(a[1])));
            Bind(physics, "addCollider", 3, 3, a => Collider3D(entities.Resolve(a[0]), String(a[1]), Table(a[2])));
            Bind(physics, "setColliderMaterial", 3, 3, a => SetExistingMaterial(entities.Resolve(a[0]), StageNineValues.Integer(a[1], 0, 15), Table(a[2]), false));
            Bind(physics2D, "setColliderMaterial", 3, 3, a => SetExistingMaterial(entities.Resolve(a[0]), StageNineValues.Integer(a[1], 0, 15), Table(a[2]), true));
            Bind(physics, "createArticulation", 2, 2, a => Articulation(entities.Resolve(a[0]), Table(a[1])));
        }

        /// <summary>Constructs a bounded native primitive collider without modifying authored assets.</summary>
        private DynValue Collider3D(EntityRecord record, string kind, Table options)
        {
            ExecutionPolicy.RequireAllocation(record.Scope); Writable(record);
            Keys(options, "size", "radius", "height", "direction", "center", "trigger");
            if (record.Object.GetComponents<UnityEngine.Collider>().Length >= 16) throw new InvalidOperationException("Collider capacity exceeded.");
            var center = options.Get("center").IsNil() ? Vector3.zero : Vector(options.Get("center"));
            var size = options.Get("size").IsNil() ? Vector3.one : Vector(options.Get("size"));
            if (center.sqrMagnitude > 1e8f || size.x <= 0 || size.y <= 0 || size.z <= 0 || size.sqrMagnitude > 1e8f) throw new ArgumentException("Invalid collider size or center.");
            var radius = Optional(options, "radius", 0.5f, 0.001f, 1000);
            var height = Optional(options, "height", 2, 0.002f, 2000);
            var direction = options.Get("direction").IsNil() ? 1 : StageNineValues.Integer(options.Get("direction"), 0, 2);
            var trigger = OptionalBool(options, "trigger", false);
            UnityEngine.Collider collider;
            switch (kind)
            {
                case "box": var box = record.Object.AddComponent<BoxCollider>(); box.center = center; box.size = size; collider = box; break;
                case "sphere": var sphere = record.Object.AddComponent<SphereCollider>(); sphere.center = center; sphere.radius = radius; collider = sphere; break;
                case "capsule":
                    if (height < radius * 2) throw new ArgumentException("Capsule height must be at least twice its radius.");
                    var capsule = record.Object.AddComponent<CapsuleCollider>(); capsule.center = center; capsule.radius = radius; capsule.height = height; capsule.direction = direction; collider = capsule; break;
                default: throw new ArgumentException("Unsupported primitive collider.");
            }
            collider.isTrigger = trigger;
            return ComponentHandle(record, collider, null);
        }

        private DynValue SetExistingMaterial(EntityRecord record, int index, Table options, bool twoD)
        {
            var list = twoD ? record.Object.GetComponents<Collider2D>().Cast<Component>().ToArray() : record.Object.GetComponents<UnityEngine.Collider>().Cast<Component>().ToArray();
            if (index >= list.Length) throw new ArgumentException("Collider index outside range.");
            SetMaterial(record, list[index], options);
            return DynValue.Nil;
        }

        private void SetMaterial(EntityRecord record, Component component, Table options)
        {
            ExecutionPolicy.RequireAllocation(record.Scope); Writable(record);
            var twoD = component is Collider2D;
            Keys(options, twoD ? new[] { "friction", "bounciness" } : new[] { "staticFriction", "dynamicFriction", "bounciness", "frictionCombine", "bounceCombine" });
            var bounce = Optional(options, "bounciness", 0, 0, 1);
            var friction = Optional(options, twoD ? "friction" : "dynamicFriction", 0.4f, 0, 1);
            var staticFriction = twoD ? friction : Optional(options, "staticFriction", 0.4f, 0, 1);
            var frictionCombine = options.Get("frictionCombine").IsNil() ? PhysicsMaterialCombine.Average : EnumValue<PhysicsMaterialCombine>(options.Get("frictionCombine"));
            var bounceCombine = options.Get("bounceCombine").IsNil() ? PhysicsMaterialCombine.Average : EnumValue<PhysicsMaterialCombine>(options.Get("bounceCombine"));
            if (!materials.ContainsKey(component) && materials.Count >= 256) throw new InvalidOperationException("Physics material capacity exceeded.");
            if (materials.TryGetValue(component, out var old)) old.Dispose();
            var lifetime = record.Scope.CreateChild("physics-material");
            try
            {
                if (component is Collider2D collider2D)
                {
                    var original = collider2D.sharedMaterial;
                    var material = new PhysicsMaterial2D("Horizen Surface") { friction = friction, bounciness = bounce };
                    lifetime.Track(new Cleanup(() => { if (collider2D != null && collider2D.sharedMaterial == material) collider2D.sharedMaterial = original; Destroy(material); }));
                    collider2D.sharedMaterial = material;
                }
                else if (component is UnityEngine.Collider collider)
                {
                    var original = collider.sharedMaterial;
                    var material = new PhysicsMaterial("Horizen Surface") { dynamicFriction = friction, staticFriction = staticFriction, bounciness = bounce, frictionCombine = frictionCombine, bounceCombine = bounceCombine };
                    lifetime.Track(new Cleanup(() => { if (collider != null && collider.sharedMaterial == material) collider.sharedMaterial = original; Destroy(material); }));
                    collider.sharedMaterial = material;
                }
                else throw new ArgumentException("Expected a collider.");
                materials.Add(component, lifetime);
                lifetime.Track(new Cleanup(() => materials.Remove(component)));
            }
            catch { lifetime.Dispose(); throw; }
        }

        private void RegisterComponentControls(Table table, EntityRecord owner, Component component, EntityRecord connected, ComponentLifetime life)
        {
            void Method(string name, int count, Action<CallbackArguments> action) => Bind(table, name, count + 1, count + 1, a =>
            {
                if (a[0].Type != DataType.Table || a[0].Table != table || !owner.Alive || !life.Alive) throw new InvalidOperationException("Invalid physics component handle.");
                ExecutionPolicy.RequireOwnership(owner.Scope); Writable(owner);
                if (connected != null) { ExecutionPolicy.RequireOwnership(connected.Scope); Writable(connected); }
                action(a); return DynValue.Nil;
            });
            if (component is UnityEngine.Collider || component is Collider2D)
            {
                Method("setMaterial", 1, a => SetMaterial(owner, component, Table(a[1])));
                Method("clearMaterial", 0, a => { if (materials.TryGetValue(component, out var lifetime)) lifetime.Dispose(); });
                return;
            }
            if (component is HingeJoint || component is HingeJoint2D)
            {
                Method("setMotor", 1, a => ConfigureMotor(component, Table(a[1])));
                Method("setLimits", 1, a => ConfigureLimits(component, Table(a[1])));
            }
            if (component is ConfigurableJoint joint)
            {
                Method("setDrive", 2, a => ConfigureDrive(joint, String(a[1]), Table(a[2])));
                Method("configureLimits", 1, a => ConfigureJointLimits(joint, Table(a[1])));
                Method("configureAxes", 1, a => ConfigureJointAxes(joint, Table(a[1])));
                Bind(table, "getConfiguration", 1, 1, a =>
                {
                    if (a[0].Type != DataType.Table || a[0].Table != table || !owner.Alive || !life.Alive) throw new InvalidOperationException("Invalid physics component handle.");
                    var result = new Table(script);
                    result.Set("x", DynValue.NewString(joint.xMotion.ToString())); result.Set("y", DynValue.NewString(joint.yMotion.ToString())); result.Set("z", DynValue.NewString(joint.zMotion.ToString()));
                    result.Set("angularX", DynValue.NewString(joint.angularXMotion.ToString())); result.Set("angularY", DynValue.NewString(joint.angularYMotion.ToString())); result.Set("angularZ", DynValue.NewString(joint.angularZMotion.ToString()));
                    result.Set("linear", DynValue.NewNumber(joint.linearLimit.limit)); result.Set("lowX", DynValue.NewNumber(joint.lowAngularXLimit.limit)); result.Set("highX", DynValue.NewNumber(joint.highAngularXLimit.limit));
                    return DynValue.NewTable(result);
                });
                Method("setTarget", 1, a =>
                {
                    var options = Table(a[1]); Keys(options, "position", "velocity", "rotation", "angularVelocity");
                    var position = options.Get("position").IsNil() ? joint.targetPosition : Vector(options.Get("position"));
                    var velocity = options.Get("velocity").IsNil() ? joint.targetVelocity : Vector(options.Get("velocity"));
                    var rotation = options.Get("rotation").IsNil() ? joint.targetRotation : Rotation(options.Get("rotation"));
                    var angular = options.Get("angularVelocity").IsNil() ? joint.targetAngularVelocity : Vector(options.Get("angularVelocity"));
                    if (position.sqrMagnitude > 1e8f || velocity.sqrMagnitude > 1e8f || angular.sqrMagnitude > 1e8f) throw new ArgumentException("Joint target outside limits.");
                    joint.targetPosition = position; joint.targetVelocity = velocity; joint.targetRotation = rotation; joint.targetAngularVelocity = angular;
                });
            }
        }

        private static void ConfigureMotor(Component component, Table options)
        {
            Keys(options, "enabled", "speed", "force", "freeSpin");
            var enabled = OptionalBool(options, "enabled", true);
            var speed = Optional(options, "speed", 0, -10000, 10000);
            var force = Optional(options, "force", 100, 0, 1000000);
            var freeSpin = OptionalBool(options, "freeSpin", false);
            if (component is HingeJoint hinge)
            {
                var motor = hinge.motor; motor.targetVelocity = speed; motor.force = force; motor.freeSpin = freeSpin;
                hinge.motor = motor; hinge.useMotor = enabled;
            }
            else if (component is HingeJoint2D hinge2D)
            {
                if (freeSpin) throw new ArgumentException("Free spin is only available for 3D hinge motors.");
                var motor = hinge2D.motor; motor.motorSpeed = speed; motor.maxMotorTorque = force;
                hinge2D.motor = motor; hinge2D.useMotor = enabled;
            }
        }

        private static void ConfigureLimits(Component component, Table options)
        {
            Keys(options, "enabled", "min", "max");
            var enabled = OptionalBool(options, "enabled", true);
            var min = Range(options.Get("min"), -180, 180); var max = Range(options.Get("max"), -180, 180);
            if (min > max) throw new ArgumentException("Inverted hinge limits.");
            if (component is HingeJoint hinge)
            { var limits = hinge.limits; limits.min = min; limits.max = max; hinge.limits = limits; hinge.useLimits = enabled; }
            else if (component is HingeJoint2D hinge2D)
            { var limits = hinge2D.limits; limits.min = min; limits.max = max; hinge2D.limits = limits; hinge2D.useLimits = enabled; }
        }

        private static void ConfigureDrive(ConfigurableJoint joint, string axis, Table options)
        {
            Keys(options, "spring", "damping", "force");
            var drive = new JointDrive { positionSpring = Range(options.Get("spring"), 0, 1000000), positionDamper = Range(options.Get("damping"), 0, 1000000), maximumForce = Range(options.Get("force"), 0, 1000000) };
            switch (axis)
            {
                case "x": joint.xDrive = drive; break;
                case "y": joint.yDrive = drive; break;
                case "z": joint.zDrive = drive; break;
                case "angularX": joint.rotationDriveMode = RotationDriveMode.XYAndZ; joint.angularXDrive = drive; break;
                case "angularYZ": joint.rotationDriveMode = RotationDriveMode.XYAndZ; joint.angularYZDrive = drive; break;
                case "slerp": joint.rotationDriveMode = RotationDriveMode.Slerp; joint.slerpDrive = drive; break;
                default: throw new ArgumentException("Unknown configurable joint drive.");
            }
        }

        /// <summary>Creates a native root or supported multi-axis articulation link on an inactive owned hierarchy.</summary>
        private DynValue Articulation(EntityRecord record, Table options)
        {
            ExecutionPolicy.RequireAllocation(record.Scope); Writable(record);
            if (!Application.isPlaying || record.Object.activeInHierarchy || record.Object.GetComponent<Rigidbody>() != null || record.Object.GetComponent<Rigidbody2D>() != null || record.Object.GetComponent<ArticulationBody>() != null || record.Object.GetComponentInChildren<ArticulationBody>(true) != null)
                throw new InvalidOperationException("Create articulations in Play Mode on inactive, body-free entities before their child links.");
            Keys(options, "joint", "mass", "immovable", "gravity", "anchor", "anchorRotation", "motion", "twist", "swingY", "swingZ", "linearAxis");
            var parent = record.Object.transform.parent;
            var parentBody = parent == null ? null : parent.GetComponent<ArticulationBody>();
            if (parent != null && (parentBody == null || !entities.TryGetRegistered(parent.gameObject, out var parentRecord) || !parentRecord.Owned)) throw new InvalidOperationException("Child link requires an owned immediate articulation parent.");
            if (parent != null && entities.TryGetRegistered(parent.gameObject, out var endpoint)) Writable(endpoint);
            var kind = options.Get("joint").IsNil() ? "FixedJoint" : String(options.Get("joint"));
            if (kind != "FixedJoint" && kind != "RevoluteJoint" && kind != "PrismaticJoint" && kind != "SphericalJoint") throw new ArgumentException("Unsupported articulation joint.");
            if (parent == null && kind != "FixedJoint") throw new ArgumentException("Root articulation must use FixedJoint.");
            var mass = Optional(options, "mass", 1, 0.001f, 100000);
            var immovable = OptionalBool(options, "immovable", false);
            var gravity = OptionalBool(options, "gravity", true);
            if (immovable && parent != null) throw new ArgumentException("Only the root may be immovable.");
            var anchor = options.Get("anchor").IsNil() ? Vector3.zero : Vector(options.Get("anchor"));
            if (anchor.sqrMagnitude > 1e6f) throw new ArgumentException("Invalid articulation anchor.");
            var rotation = options.Get("anchorRotation").IsNil() ? Quaternion.identity : Rotation(options.Get("anchorRotation"));
            var motion = options.Get("motion").IsNil() ? ArticulationDofLock.FreeMotion : EnumValue<ArticulationDofLock>(options.Get("motion"));
            var twist = options.Get("twist").IsNil() ? ArticulationDofLock.FreeMotion : EnumValue<ArticulationDofLock>(options.Get("twist"));
            var swingY = options.Get("swingY").IsNil() ? ArticulationDofLock.FreeMotion : EnumValue<ArticulationDofLock>(options.Get("swingY"));
            var swingZ = options.Get("swingZ").IsNil() ? ArticulationDofLock.FreeMotion : EnumValue<ArticulationDofLock>(options.Get("swingZ"));
            var linearAxis = options.Get("linearAxis").IsNil() ? "x" : String(options.Get("linearAxis"));
            if (linearAxis != "x" && linearAxis != "y" && linearAxis != "z") throw new ArgumentException("Unknown prismatic axis.");
            if (kind == "SphericalJoint" && twist == ArticulationDofLock.LockedMotion && swingY == ArticulationDofLock.LockedMotion && swingZ == ArticulationDofLock.LockedMotion) throw new ArgumentException("Use a fixed joint for a fully locked link.");
            var body = record.Object.AddComponent<ArticulationBody>();
            try
            {
                body.mass = mass; body.useGravity = gravity;
                if (parent == null) body.immovable = immovable;
                else
                {
                    body.anchorPosition = anchor; body.anchorRotation = rotation;
                    body.jointType = (ArticulationJointType)Enum.Parse(typeof(ArticulationJointType), kind);
                    if (kind == "RevoluteJoint") body.twistLock = motion;
                    if (kind == "PrismaticJoint")
                    {
                        body.linearLockX = linearAxis == "x" ? motion : ArticulationDofLock.LockedMotion;
                        body.linearLockY = linearAxis == "y" ? motion : ArticulationDofLock.LockedMotion;
                        body.linearLockZ = linearAxis == "z" ? motion : ArticulationDofLock.LockedMotion;
                    }
                    if (kind == "SphericalJoint") { body.twistLock = twist; body.swingYLock = swingY; body.swingZLock = swingZ; }
                }
                var table = new Table(script);
                void Check(CallbackArguments a, bool write)
                {
                    if (a[0].Type != DataType.Table || a[0].Table != table || !record.Alive || body == null || record.Object.transform.parent != parent) throw new InvalidOperationException("Invalid articulation handle or changed hierarchy.");
                    if (write)
                    {
                        Writable(record);
                        if (parent != null)
                        {
                            if (!entities.TryGetRegistered(parent.gameObject, out var parentEntity) || !parentEntity.Alive || !parentEntity.Owned) throw new InvalidOperationException("Articulation parent is unavailable.");
                            Writable(parentEntity);
                        }
                    }
                }
                Bind(table, "getPosition", 1, 1, a => { Check(a, false); return Vector(script, body.transform.position); });
                Bind(table, "getJointPosition", 1, 1, a => { Check(a, false); var data = body.jointPosition; return data.dofCount == 0 ? DynValue.Nil : DynValue.NewNumber(data[0]); });
                Bind(table, "getJointPositions", 1, 1, a =>
                {
                    Check(a, false); var data = body.jointPosition; var list = new Table(script);
                    for (var i = 0; i < data.dofCount; i++) list.Set(i + 1, DynValue.NewNumber(data[i]));
                    return DynValue.NewTable(list);
                });
                Bind(table, "setDrive", 2, 3, a =>
                {
                    Check(a, true);
                    if (parent == null || kind == "FixedJoint") throw new InvalidOperationException("Only movable articulation links have drives.");
                    var axis = a.Count == 3 ? String(a[1]) : kind == "PrismaticJoint" ? linearAxis : "x";
                    if (axis != "x" && axis != "y" && axis != "z" || kind == "RevoluteJoint" && axis != "x" || kind == "PrismaticJoint" && axis != linearAxis) throw new ArgumentException("Axis is not supported by this joint.");
                    if (kind == "SphericalJoint" && (axis == "x" ? body.twistLock : axis == "y" ? body.swingYLock : body.swingZLock) == ArticulationDofLock.LockedMotion) throw new InvalidOperationException("Cannot drive a locked axis.");
                    var spec = Table(a[a.Count - 1]); Keys(spec, "lower", "upper", "stiffness", "damping", "force", "target", "velocity");
                    var lower = Range(spec.Get("lower"), -10000, 10000); var upper = Range(spec.Get("upper"), -10000, 10000);
                    if (lower > upper) throw new ArgumentException("Inverted drive limits.");
                    var drive = axis == "x" ? body.xDrive : axis == "y" ? body.yDrive : body.zDrive; drive.lowerLimit = lower; drive.upperLimit = upper;
                    drive.stiffness = Range(spec.Get("stiffness"), 0, 1000000); drive.damping = Range(spec.Get("damping"), 0, 1000000); drive.forceLimit = Range(spec.Get("force"), 0, 1000000);
                    drive.target = Range(spec.Get("target"), -10000, 10000); drive.targetVelocity = Optional(spec, "velocity", 0, -10000, 10000); if (axis == "x") body.xDrive = drive; else if (axis == "y") body.yDrive = drive; else body.zDrive = drive;
                    return DynValue.Nil;
                });
                return DynValue.NewTable(table);
            }
            catch { EntityService.DestroyObject(body); throw; }
        }
    }
}
