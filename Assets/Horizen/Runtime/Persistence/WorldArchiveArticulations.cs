using System;
using System.Collections.Generic;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Persistence
{
    /// <summary>Portable generated articulation link configuration and reduced-coordinate state.</summary>
    internal static class WorldArchiveArticulations
    {
        internal static DynValue Capture(Script script, GameObject root)
        {
            var body = root.GetComponent<ArticulationBody>();
            if (body == null) return DynValue.Nil;
            if (!Application.isPlaying || !root.activeInHierarchy) throw new InvalidOperationException("Articulation capture requires an active Play Mode hierarchy.");
            var row = new Table(script);
            void Set(string name, float value) => row.Set(name, DynValue.NewNumber(value));
            void Flag(string name, bool value) => row.Set(name, DynValue.NewBoolean(value));
            void Lock(string name, ArticulationDofLock value) => row.Set(name, DynValue.NewNumber((int)value));
            Flag("root", body.isRoot); Flag("immovable", body.isRoot && body.immovable); Flag("gravity", body.useGravity);
            Set("mass", body.mass); Set("linearDamping", body.linearDamping); Set("angularDamping", body.angularDamping); Set("jointFriction", body.jointFriction);
            if (body.isRoot)
            {
                row.Set("velocity", Vector(script, body.immovable ? Vector3.zero : body.linearVelocity)); row.Set("angularVelocity", Vector(script, body.immovable ? Vector3.zero : body.angularVelocity));
            }
            else
            {
                row.Set("joint", DynValue.NewNumber((int)body.jointType));
                Flag("matchAnchors", body.matchAnchors);
                row.Set("anchor", Vector(script, body.anchorPosition)); row.Set("anchorRotation", Rotation(script, body.anchorRotation));
                row.Set("parentAnchor", Vector(script, body.parentAnchorPosition)); row.Set("parentAnchorRotation", Rotation(script, body.parentAnchorRotation));
                Lock("linearX", body.linearLockX); Lock("linearY", body.linearLockY); Lock("linearZ", body.linearLockZ); Lock("twist", body.twistLock); Lock("swingY", body.swingYLock); Lock("swingZ", body.swingZLock);
                row.Set("xDrive", Drive(script, body.xDrive)); row.Set("yDrive", Drive(script, body.yDrive)); row.Set("zDrive", Drive(script, body.zDrive));
                row.Set("position", Coordinates(script, body.jointPosition)); row.Set("velocity", Coordinates(script, body.jointVelocity));
            }
            var result = DynValue.NewTable(row); Validate(result); return result;
        }

        private static DynValue Coordinates(Script script, ArticulationReducedSpace value)
        {
            var row = new Table(script);
            for (var i = 0; i < value.dofCount; i++) row.Set(i + 1, DynValue.NewNumber(value[i]));
            return DynValue.NewTable(row);
        }

        private static DynValue Drive(Script script, ArticulationDrive drive)
        {
            var row = new Table(script);
            void Set(string key, float value) => row.Set(key, DynValue.NewNumber(value));
            Set("lower", drive.lowerLimit); Set("upper", drive.upperLimit); Set("stiffness", drive.stiffness); Set("damping", drive.damping);
            if (!float.IsPositiveInfinity(drive.forceLimit)) Set("force", drive.forceLimit);
            Set("target", drive.target); Set("velocity", drive.targetVelocity);
            row.Set("driveType", DynValue.NewString(drive.driveType.ToString()));
            return DynValue.NewTable(row);
        }

        private static ArticulationDrive ReadDrive(Table row)
        {
            Keys(row, "lower", "upper", "stiffness", "damping", "force", "target", "velocity", "driveType");
            var lower = Range(row.Get("lower"), -100000, 100000); var upper = Range(row.Get("upper"), lower, 100000);
            if (!Enum.TryParse<ArticulationDriveType>(String(row.Get("driveType")), false, out var type) || !Enum.IsDefined(typeof(ArticulationDriveType), type)) throw new ArgumentException("Invalid articulation drive type.");
            return new ArticulationDrive { lowerLimit = lower, upperLimit = upper, stiffness = Range(row.Get("stiffness"), 0, 10000000), damping = Range(row.Get("damping"), 0, 10000000), forceLimit = row.Get("force").IsNil() ? float.PositiveInfinity : Range(row.Get("force"), 0, float.MaxValue), target = Range(row.Get("target"), -100000, 100000), targetVelocity = Range(row.Get("velocity"), -100000, 100000), driveType = type };
        }

        internal static void Validate(DynValue input)
        {
            if (input.IsNil()) return;
            var row = Table(input); var root = Boolean(row.Get("root"));
            if (root) Keys(row, "root", "immovable", "gravity", "mass", "linearDamping", "angularDamping", "jointFriction", "velocity", "angularVelocity");
            else Keys(row, "root", "immovable", "gravity", "mass", "linearDamping", "angularDamping", "jointFriction", "joint", "matchAnchors", "anchor", "anchorRotation", "parentAnchor", "parentAnchorRotation", "linearX", "linearY", "linearZ", "twist", "swingY", "swingZ", "xDrive", "yDrive", "zDrive", "position", "velocity");
            if (Boolean(row.Get("immovable")) && !root) throw new ArgumentException("Only articulation roots may be immovable.");
            Boolean(row.Get("gravity")); Range(row.Get("mass"), 0.001f, 100000); Range(row.Get("linearDamping"), 0, 10000); Range(row.Get("angularDamping"), 0, 10000); Range(row.Get("jointFriction"), 0, 10000);
            if (root) { Vector(row.Get("velocity")); Vector(row.Get("angularVelocity")); return; }
            var joint = (ArticulationJointType)Int(row.Get("joint"), 0, 3);
            Boolean(row.Get("matchAnchors")); Vector(row.Get("anchor")); Rotation(row.Get("anchorRotation")); Vector(row.Get("parentAnchor")); Rotation(row.Get("parentAnchorRotation"));
            int Dof(params string[] names)
            {
                var count = 0;
                foreach (var name in names) if ((ArticulationDofLock)Int(row.Get(name), 0, 2) != ArticulationDofLock.LockedMotion) count++;
                return count;
            }
            var linear = Dof("linearX", "linearY", "linearZ"); var angular = Dof("twist", "swingY", "swingZ");
            var dof = joint == ArticulationJointType.FixedJoint ? 0 : joint == ArticulationJointType.PrismaticJoint ? linear : joint == ArticulationJointType.RevoluteJoint ? Dof("twist") : angular;
            if (joint == ArticulationJointType.PrismaticJoint && dof != 1 || joint == ArticulationJointType.RevoluteJoint && dof != 1 || joint == ArticulationJointType.SphericalJoint && dof == 0) throw new ArgumentException("Invalid articulation degrees of freedom.");
            foreach (var key in new[] { "xDrive", "yDrive", "zDrive" }) ReadDrive(Table(row.Get(key)));
            foreach (var key in new[] { "position", "velocity" })
            {
                var data = Table(row.Get(key)); WorldArchiveService.Dense(data, 3);
                if (data.Length != dof) throw new ArgumentException("Articulation coordinate count mismatch.");
                foreach (var value in data.Pairs) Range(value.Value, -100000, 100000);
            }
        }

        internal static void Prepare(GameObject root, DynValue input)
        {
            if (input.IsNil()) return;
            if (!Application.isPlaying || root.activeInHierarchy) throw new InvalidOperationException("Articulation reconstruction requires an inactive candidate in Play Mode.");
            var row = Table(input); var isRoot = Boolean(row.Get("root"));
            if (isRoot != (root.transform.parent == null) || !isRoot && root.transform.parent.GetComponent<ArticulationBody>() == null) throw new InvalidOperationException("Articulation parent roster mismatch.");
            var body = root.AddComponent<ArticulationBody>();
            body.mass = Number(row.Get("mass")); body.useGravity = Boolean(row.Get("gravity")); body.linearDamping = Number(row.Get("linearDamping")); body.angularDamping = Number(row.Get("angularDamping")); body.jointFriction = Number(row.Get("jointFriction"));
            if (isRoot) { body.immovable = Boolean(row.Get("immovable")); return; }
            body.matchAnchors = false; body.anchorPosition = Vector(row.Get("anchor")); body.anchorRotation = Rotation(row.Get("anchorRotation")); body.parentAnchorPosition = Vector(row.Get("parentAnchor")); body.parentAnchorRotation = Rotation(row.Get("parentAnchorRotation"));
            body.jointType = (ArticulationJointType)Int(row.Get("joint"), 0, 3);
            ArticulationDofLock Lock(string key) => (ArticulationDofLock)Int(row.Get(key), 0, 2);
            if (body.jointType == ArticulationJointType.PrismaticJoint) { body.linearLockX = Lock("linearX"); body.linearLockY = Lock("linearY"); body.linearLockZ = Lock("linearZ"); }
            if (body.jointType == ArticulationJointType.RevoluteJoint || body.jointType == ArticulationJointType.SphericalJoint) body.twistLock = Lock("twist");
            if (body.jointType == ArticulationJointType.SphericalJoint) { body.swingYLock = Lock("swingY"); body.swingZLock = Lock("swingZ"); }
            body.xDrive = ReadDrive(row.Get("xDrive").Table); body.yDrive = ReadDrive(row.Get("yDrive").Table); body.zDrive = ReadDrive(row.Get("zDrive").Table);
            body.matchAnchors = Boolean(row.Get("matchAnchors"));
        }

        internal static void Finish(GameObject root, DynValue input)
        {
            if (input.IsNil()) return;
            var row = input.Table; var body = root.GetComponent<ArticulationBody>();
            if (body == null || body.isRoot != Boolean(row.Get("root"))) throw new InvalidOperationException("Articulation was not initialized.");
            if (body.isRoot)
            {
                if (!body.immovable) { body.linearVelocity = Vector(row.Get("velocity")); body.angularVelocity = Vector(row.Get("angularVelocity")); }
                return;
            }
            var position = row.Get("position").Table; var velocity = row.Get("velocity").Table;
            if (body.jointPosition.dofCount != position.Length || body.jointVelocity.dofCount != velocity.Length) throw new InvalidOperationException("Native articulation coordinate count changed.");
            if (position.Length == 0) return;
            ArticulationReducedSpace Read(Table data) => data.Length == 1 ? new ArticulationReducedSpace(Number(data.Get(1))) : data.Length == 2 ? new ArticulationReducedSpace(Number(data.Get(1)), Number(data.Get(2))) : new ArticulationReducedSpace(Number(data.Get(1)), Number(data.Get(2)), Number(data.Get(3)));
            body.jointPosition = Read(position); body.jointVelocity = Read(velocity);
        }
    }
}
