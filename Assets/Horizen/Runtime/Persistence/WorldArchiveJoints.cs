using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Entities;
using Horizen.Lifetimes;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Persistence
{
    /// <summary>Restores supported 3D joint configuration after every stable endpoint has been created.</summary>
    internal static class WorldArchiveJoints
    {
        internal static bool Supported(Component value) => value is FixedJoint || value is HingeJoint || value is SpringJoint || value is ConfigurableJoint;

        internal static DynValue Capture(Script script, GameObject root, Dictionary<Transform, string> tracked)
        {
            var rows = new Table(script);
            foreach (var joint in root.GetComponents<Joint>())
            {
                if (!Supported(joint) || joint.connectedArticulationBody != null || root.GetComponent<Rigidbody>() == null) throw new InvalidOperationException("Unsupported joint or body layout.");
                if (rows.Length >= 16) throw new InvalidOperationException("Joint capacity exceeded.");
                var row = new Table(script);
                void Set(string key, float value) => row.Set(key, DynValue.NewNumber(value));
                void Flag(string key, bool value) => row.Set(key, DynValue.NewBoolean(value));
                if (joint.connectedBody != null)
                {
                    if (!tracked.TryGetValue(joint.connectedBody.transform, out var key) || joint.connectedBody.gameObject.scene != root.scene || joint.connectedBody.gameObject == root) throw new InvalidOperationException("Joint endpoint requires an independent stable ID in the same scene.");
                    row.Set("connected", DynValue.NewString(key));
                }
                row.Set("type", DynValue.NewString(joint.GetType().Name)); row.Set("anchor", Vector(script, joint.anchor)); row.Set("connectedAnchor", Vector(script, joint.connectedAnchor)); row.Set("axis", Vector(script, joint.axis));
                Flag("collision", joint.enableCollision); Flag("preprocessing", joint.enablePreprocessing); Flag("autoAnchor", joint.autoConfigureConnectedAnchor);
                // Nil represents an unbreakable native threshold rather than a nonportable infinity.
                if (!float.IsPositiveInfinity(joint.breakForce)) Set("breakForce", joint.breakForce);
                if (!float.IsPositiveInfinity(joint.breakTorque)) Set("breakTorque", joint.breakTorque);
                Set("massScale", joint.massScale); Set("connectedMassScale", joint.connectedMassScale);
                if (joint is HingeJoint hinge)
                {
                    Flag("useMotor", hinge.useMotor); Flag("useLimits", hinge.useLimits); Flag("useSpring", hinge.useSpring);
                    Set("motorSpeed", hinge.motor.targetVelocity); Set("motorForce", hinge.motor.force); Flag("freeSpin", hinge.motor.freeSpin);
                    Set("min", hinge.limits.min); Set("max", hinge.limits.max); Set("bounce", hinge.limits.bounciness); Set("bounceVelocity", hinge.limits.bounceMinVelocity); Set("contactDistance", hinge.limits.contactDistance);
                    Set("spring", hinge.spring.spring); Set("damper", hinge.spring.damper); Set("target", hinge.spring.targetPosition);
                }
                if (joint is ConfigurableJoint configurable) row.Set("configuration", CaptureConfiguration(script, configurable));
                if (joint is SpringJoint spring)
                { Set("spring", spring.spring); Set("damper", spring.damper); Set("min", spring.minDistance); Set("max", spring.maxDistance); Set("tolerance", spring.tolerance); }
                rows.Set(rows.Length + 1, DynValue.NewTable(row));
            }
            var result = DynValue.NewTable(rows); Validate(result); return result;
        }

        internal static void Validate(DynValue input)
        {
            if (input.IsNil()) return;
            var rows = Table(input); WorldArchiveService.Dense(rows, 16);
            foreach (var entry in rows.Pairs)
            {
                var row = Table(entry.Value); var type = String(row.Get("type"));
                var keys = new[] { "type", "connected", "anchor", "connectedAnchor", "axis", "collision", "preprocessing", "autoAnchor", "breakForce", "breakTorque", "massScale", "connectedMassScale" };
                if (type == "HingeJoint") keys = keys.Concat(new[] { "useMotor", "useLimits", "useSpring", "motorSpeed", "motorForce", "freeSpin", "min", "max", "bounce", "bounceVelocity", "contactDistance", "spring", "damper", "target" }).ToArray();
                else if (type == "SpringJoint") keys = keys.Concat(new[] { "spring", "damper", "min", "max", "tolerance" }).ToArray();
                else if (type == "ConfigurableJoint") keys = keys.Concat(new[] { "configuration" }).ToArray();
                else if (type != "FixedJoint") throw new ArgumentException("Unsupported joint type.");
                Keys(row, keys);
                if (!row.Get("connected").IsNil()) PersistenceService.RecordName(row.Get("connected"));
                Vector(row.Get("anchor")); Vector(row.Get("connectedAnchor")); if (Vector(row.Get("axis")).sqrMagnitude < 0.000001f) throw new ArgumentException("Invalid joint axis.");
                foreach (var key in new[] { "collision", "preprocessing", "autoAnchor" }) Boolean(row.Get(key));
                foreach (var key in new[] { "breakForce", "breakTorque" }) if (!row.Get(key).IsNil()) Range(row.Get(key), 0, float.MaxValue);
                Range(row.Get("massScale"), 0.00001f, 100000); Range(row.Get("connectedMassScale"), 0.00001f, 100000);
                if (type == "HingeJoint" || type == "SpringJoint")
                {
                    Range(row.Get("spring"), 0, 10000000); Range(row.Get("damper"), 0, 10000000);
                    var min = Range(row.Get("min"), type == "HingeJoint" ? -180 : 0, type == "HingeJoint" ? 180 : 100000);
                    Range(row.Get("max"), min, type == "HingeJoint" ? 180 : 100000);
                }
                if (type == "HingeJoint")
                {
                    foreach (var key in new[] { "useMotor", "useLimits", "useSpring", "freeSpin" }) Boolean(row.Get(key));
                    Range(row.Get("motorSpeed"), -100000, 100000); Range(row.Get("motorForce"), 0, 10000000); Range(row.Get("bounce"), 0, 1); Range(row.Get("bounceVelocity"), 0, 100000); Range(row.Get("contactDistance"), 0, 180); Range(row.Get("target"), -180, 180);
                }
                if (type == "SpringJoint") Range(row.Get("tolerance"), 0, 100000);
                if (type == "ConfigurableJoint") ValidateConfiguration(Table(row.Get("configuration")));
            }
        }

        internal static void ValidateEndpoints(DynValue input, string self, string scene, Func<string, bool> valid)
        {
            if (input.IsNil()) return;
            foreach (var entry in input.Table.Pairs)
            {
                var value = entry.Value.Table.Get("connected");
                if (!value.IsNil() && (value.String == self || !valid(value.String))) throw new ArgumentException("Missing, cross-scene or invalid joint endpoint in " + scene + ": " + self);
            }
        }

        internal static void Restore(EntityRecord owner, DynValue input, Func<string, EntityRecord> resolve, bool prefab)
        {
            if (input.IsNil()) return;
            var root = owner.Object; var rows = Table(input); var authored = root.GetComponents<Joint>();
            if (prefab && authored.Length != rows.Length || rows.Length != 0 && root.GetComponent<Rigidbody>() == null) throw new InvalidOperationException("Joint roster or body mismatch.");
            for (var i = 1; i <= rows.Length; i++)
            {
                var row = Table(rows.Get(i)); var type = row.Get("type").String;
                Joint joint;
                if (prefab) { joint = authored[i - 1]; if (joint.GetType().Name != type) throw new InvalidOperationException("Authored joint type changed."); }
                else joint = type == "FixedJoint" ? (Joint)root.AddComponent<FixedJoint>() : type == "HingeJoint" ? (Joint)root.AddComponent<HingeJoint>() : type == "SpringJoint" ? (Joint)root.AddComponent<SpringJoint>() : root.AddComponent<ConfigurableJoint>();
                var connected = row.Get("connected"); var endpoint = connected.IsNil() ? null : resolve(connected.String); var body = endpoint?.Object.GetComponent<Rigidbody>();
                if (!connected.IsNil() && body == null) throw new InvalidOperationException("Joint endpoint body missing.");
                joint.autoConfigureConnectedAnchor = false; joint.connectedBody = body; joint.anchor = Vector(row.Get("anchor")); joint.axis = Vector(row.Get("axis")); joint.connectedAnchor = Vector(row.Get("connectedAnchor"));
                joint.enableCollision = Boolean(row.Get("collision")); joint.enablePreprocessing = Boolean(row.Get("preprocessing")); joint.massScale = Number(row.Get("massScale")); joint.connectedMassScale = Number(row.Get("connectedMassScale"));
                joint.breakForce = row.Get("breakForce").IsNil() ? float.PositiveInfinity : Number(row.Get("breakForce")); joint.breakTorque = row.Get("breakTorque").IsNil() ? float.PositiveInfinity : Number(row.Get("breakTorque"));
                joint.autoConfigureConnectedAnchor = Boolean(row.Get("autoAnchor"));
                if (joint is HingeJoint hinge)
                {
                    hinge.motor = new JointMotor { targetVelocity = Number(row.Get("motorSpeed")), force = Number(row.Get("motorForce")), freeSpin = Boolean(row.Get("freeSpin")) };
                    hinge.limits = new JointLimits { min = Number(row.Get("min")), max = Number(row.Get("max")), bounciness = Number(row.Get("bounce")), bounceMinVelocity = Number(row.Get("bounceVelocity")), contactDistance = Number(row.Get("contactDistance")) };
                    hinge.spring = new JointSpring { spring = Number(row.Get("spring")), damper = Number(row.Get("damper")), targetPosition = Number(row.Get("target")) };
                    hinge.useLimits = Boolean(row.Get("useLimits")); hinge.useSpring = Boolean(row.Get("useSpring")); hinge.useMotor = Boolean(row.Get("useMotor"));
                }
                if (joint is ConfigurableJoint configurable) ApplyConfiguration(configurable, row.Get("configuration").Table);
                if (joint is SpringJoint spring)
                { spring.spring = Number(row.Get("spring")); spring.damper = Number(row.Get("damper")); spring.minDistance = Number(row.Get("min")); spring.maxDistance = Number(row.Get("max")); spring.tolerance = Number(row.Get("tolerance")); }
                var lifetime = new JointLifetime(joint);
                lifetime.Owner = owner.Scope.Track(lifetime);
                if (endpoint != null) lifetime.Endpoint = endpoint.Scope.TrackDependency(lifetime);
            }
        }
        private static DynValue CaptureConfiguration(Script script, ConfigurableJoint joint)
        {
            var row = new Table(script);
            void Set(string key, float value) => row.Set(key, DynValue.NewNumber(value));
            void Limit(string key, SoftJointLimit value)
            {
                var spec = new Table(script); spec.Set("limit", DynValue.NewNumber(value.limit)); spec.Set("bounce", DynValue.NewNumber(value.bounciness)); spec.Set("contact", DynValue.NewNumber(value.contactDistance)); row.Set(key, DynValue.NewTable(spec));
            }
            void Spring(string key, SoftJointLimitSpring value)
            {
                var spec = new Table(script); spec.Set("spring", DynValue.NewNumber(value.spring)); spec.Set("damping", DynValue.NewNumber(value.damper)); row.Set(key, DynValue.NewTable(spec));
            }
            void Drive(string key, JointDrive value)
            {
                var spec = new Table(script); spec.Set("spring", DynValue.NewNumber(value.positionSpring)); spec.Set("damping", DynValue.NewNumber(value.positionDamper));
                if (!float.IsPositiveInfinity(value.maximumForce)) spec.Set("force", DynValue.NewNumber(value.maximumForce));
                spec.Set("acceleration", DynValue.NewBoolean(value.useAcceleration)); row.Set(key, DynValue.NewTable(spec));
            }
            Set("x", (int)joint.xMotion); Set("y", (int)joint.yMotion); Set("z", (int)joint.zMotion); Set("ax", (int)joint.angularXMotion); Set("ay", (int)joint.angularYMotion); Set("az", (int)joint.angularZMotion);
            row.Set("secondary", Vector(script, joint.secondaryAxis)); row.Set("position", Vector(script, joint.targetPosition)); row.Set("velocity", Vector(script, joint.targetVelocity)); row.Set("rotation", Rotation(script, joint.targetRotation)); row.Set("angularVelocity", Vector(script, joint.targetAngularVelocity));
            row.Set("worldSpace", DynValue.NewBoolean(joint.configuredInWorldSpace)); row.Set("swapBodies", DynValue.NewBoolean(joint.swapBodies)); Set("rotationDrive", (int)joint.rotationDriveMode);
            Set("projectionMode", (int)joint.projectionMode); Set("projectionDistance", joint.projectionDistance); Set("projectionAngle", joint.projectionAngle);
            Limit("linear", joint.linearLimit); Limit("lowX", joint.lowAngularXLimit); Limit("highX", joint.highAngularXLimit); Limit("angularY", joint.angularYLimit); Limit("angularZ", joint.angularZLimit);
            Spring("linearSpring", joint.linearLimitSpring); Spring("angularXSpring", joint.angularXLimitSpring); Spring("angularYZSpring", joint.angularYZLimitSpring);
            Drive("xDrive", joint.xDrive); Drive("yDrive", joint.yDrive); Drive("zDrive", joint.zDrive); Drive("angularXDrive", joint.angularXDrive); Drive("angularYZDrive", joint.angularYZDrive); Drive("slerpDrive", joint.slerpDrive);
            return DynValue.NewTable(row);
        }

        private static SoftJointLimit ReadLimit(Table row, float min, float max)
        {
            Keys(row, "limit", "bounce", "contact");
            return new SoftJointLimit { limit = Range(row.Get("limit"), min, max), bounciness = Range(row.Get("bounce"), 0, 1), contactDistance = Range(row.Get("contact"), 0, 100000) };
        }

        private static SoftJointLimitSpring ReadSpring(Table row)
        {
            Keys(row, "spring", "damping");
            return new SoftJointLimitSpring { spring = Range(row.Get("spring"), 0, 10000000), damper = Range(row.Get("damping"), 0, 10000000) };
        }

        private static JointDrive ReadDrive(Table row)
        {
            Keys(row, "spring", "damping", "force", "acceleration");
            return new JointDrive { positionSpring = Range(row.Get("spring"), 0, 10000000), positionDamper = Range(row.Get("damping"), 0, 10000000), maximumForce = row.Get("force").IsNil() ? float.PositiveInfinity : Range(row.Get("force"), 0, float.MaxValue), useAcceleration = Boolean(row.Get("acceleration")) };
        }

        private static void ValidateConfiguration(Table row)
        {
            Keys(row, "x", "y", "z", "ax", "ay", "az", "secondary", "position", "velocity", "rotation", "angularVelocity", "worldSpace", "swapBodies", "rotationDrive", "projectionMode", "projectionDistance", "projectionAngle", "linear", "lowX", "highX", "angularY", "angularZ", "linearSpring", "angularXSpring", "angularYZSpring", "xDrive", "yDrive", "zDrive", "angularXDrive", "angularYZDrive", "slerpDrive");
            foreach (var key in new[] { "x", "y", "z", "ax", "ay", "az" }) Int(row.Get(key), 0, 2);
            if (Vector(row.Get("secondary")).sqrMagnitude < 0.000001f) throw new ArgumentException("Invalid secondary joint axis.");
            Vector(row.Get("position")); Vector(row.Get("velocity")); Rotation(row.Get("rotation")); Vector(row.Get("angularVelocity")); Boolean(row.Get("worldSpace")); Boolean(row.Get("swapBodies"));
            Int(row.Get("rotationDrive"), 0, 1); Int(row.Get("projectionMode"), 0, 2); Range(row.Get("projectionDistance"), 0, 100000); Range(row.Get("projectionAngle"), 0, 180);
            ReadLimit(Table(row.Get("linear")), 0, 100000); var low = ReadLimit(Table(row.Get("lowX")), -180, 180); ReadLimit(Table(row.Get("highX")), low.limit, 180);
            ReadLimit(Table(row.Get("angularY")), 0, 180); ReadLimit(Table(row.Get("angularZ")), 0, 180);
            foreach (var key in new[] { "linearSpring", "angularXSpring", "angularYZSpring" }) ReadSpring(Table(row.Get(key)));
            foreach (var key in new[] { "xDrive", "yDrive", "zDrive", "angularXDrive", "angularYZDrive", "slerpDrive" }) ReadDrive(Table(row.Get(key)));
        }

        private static void ApplyConfiguration(ConfigurableJoint joint, Table row)
        {
            ConfigurableJointMotion Motion(string key) => (ConfigurableJointMotion)Int(row.Get(key), 0, 2);
            joint.xMotion = Motion("x"); joint.yMotion = Motion("y"); joint.zMotion = Motion("z"); joint.angularXMotion = Motion("ax"); joint.angularYMotion = Motion("ay"); joint.angularZMotion = Motion("az");
            joint.secondaryAxis = Vector(row.Get("secondary")); joint.configuredInWorldSpace = Boolean(row.Get("worldSpace")); joint.swapBodies = Boolean(row.Get("swapBodies"));
            joint.linearLimit = ReadLimit(row.Get("linear").Table, 0, 100000); joint.lowAngularXLimit = ReadLimit(row.Get("lowX").Table, -180, 180); joint.highAngularXLimit = ReadLimit(row.Get("highX").Table, -180, 180);
            joint.angularYLimit = ReadLimit(row.Get("angularY").Table, 0, 180); joint.angularZLimit = ReadLimit(row.Get("angularZ").Table, 0, 180);
            joint.linearLimitSpring = ReadSpring(row.Get("linearSpring").Table); joint.angularXLimitSpring = ReadSpring(row.Get("angularXSpring").Table); joint.angularYZLimitSpring = ReadSpring(row.Get("angularYZSpring").Table);
            joint.targetPosition = Vector(row.Get("position")); joint.targetVelocity = Vector(row.Get("velocity")); joint.targetRotation = Rotation(row.Get("rotation")); joint.targetAngularVelocity = Vector(row.Get("angularVelocity"));
            joint.rotationDriveMode = (RotationDriveMode)Int(row.Get("rotationDrive"), 0, 1); joint.xDrive = ReadDrive(row.Get("xDrive").Table); joint.yDrive = ReadDrive(row.Get("yDrive").Table); joint.zDrive = ReadDrive(row.Get("zDrive").Table);
            joint.angularXDrive = ReadDrive(row.Get("angularXDrive").Table); joint.angularYZDrive = ReadDrive(row.Get("angularYZDrive").Table); joint.slerpDrive = ReadDrive(row.Get("slerpDrive").Table);
            joint.projectionMode = (JointProjectionMode)Int(row.Get("projectionMode"), 0, 2); joint.projectionDistance = Number(row.Get("projectionDistance")); joint.projectionAngle = Number(row.Get("projectionAngle"));
        }

        private sealed class JointLifetime : IDisposable
        {
            private Joint joint;
            internal ResourceScope.Registration Owner, Endpoint;
            internal JointLifetime(Joint joint) => this.joint = joint;
            public void Dispose()
            {
                Owner?.Dispose(); Endpoint?.Dispose(); Owner = null; Endpoint = null;
                if (joint != null) EntityService.DestroyObject(joint); joint = null;
            }
        }
    }
}
