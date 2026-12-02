using System;
using System.Linq;
using Horizen.Entities;
using Horizen.Lifetimes;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Gameplay.Physics
{
    internal sealed partial class PhysicsExtensions
    {
        /// <summary>Builds a privately owned collider mesh from bounded Lua geometry.</summary>
        private DynValue MeshColliderFromGeometry(EntityRecord record, Table options)
        {
            ExecutionPolicy.RequireAllocation(record.Scope); Writable(record);
            Keys(options, "vertices", "triangles", "convex", "trigger");
            if (record.Object.GetComponents<UnityEngine.Collider>().Length >= 16) throw new InvalidOperationException("Collider capacity exceeded.");
            var convex = OptionalBool(options, "convex", true); var trigger = OptionalBool(options, "trigger", false);
            var rigidbody = record.Object.GetComponentInParent<Rigidbody>();
            if (!convex && (trigger || rigidbody != null && !rigidbody.isKinematic || record.Object.GetComponentInParent<ArticulationBody>() != null)) throw new ArgumentException("Nonconvex collider requires a static or kinematic body and cannot be a trigger.");
            var vertices = Table(options.Get("vertices")); var triangles = Table(options.Get("triangles"));
            if (vertices.MetaTable != null || vertices.Length < (convex ? 4 : 3) || vertices.Length > (convex ? 255 : 4096) || vertices.Pairs.Count() != vertices.Length ||
                triangles.MetaTable != null || triangles.Length < 3 || triangles.Length > (convex ? 765 : 12288) || triangles.Length % 3 != 0 || triangles.Pairs.Count() != triangles.Length) throw new ArgumentException("Invalid mesh geometry capacity.");
            var points = new Vector3[vertices.Length]; var indices = new int[triangles.Length];
            for (var i = 0; i < points.Length; i++)
            {
                points[i] = Vector(vertices.Get(i + 1));
                if (points[i].sqrMagnitude > 1e8f) throw new ArgumentException("Mesh vertex outside limits.");
            }
            for (var i = 0; i < indices.Length; i++) indices[i] = StageNineValues.Integer(triangles.Get(i + 1), 1, points.Length) - 1;
            for (var i = 0; i < indices.Length; i += 3)
                if (Vector3.Cross(points[indices[i + 1]] - points[indices[i]], points[indices[i + 2]] - points[indices[i]]).sqrMagnitude < 1e-12f) throw new ArgumentException("Degenerate collider triangle.");
            if (convex)
            {
                var origin = points[indices[0]]; var normal = Vector3.Cross(points[indices[1]] - origin, points[indices[2]] - origin).normalized;
                if (!points.Any(point => Mathf.Abs(Vector3.Dot(point - origin, normal)) > 0.0001f)) throw new ArgumentException("Convex mesh requires noncoplanar points.");
            }
            var mesh = new Mesh { name = "Horizen Collider Mesh", hideFlags = HideFlags.DontSave };
            MeshCollider collider = null;
            try
            {
                mesh.vertices = points; mesh.triangles = indices; mesh.RecalculateBounds();
                collider = record.Object.AddComponent<MeshCollider>(); collider.sharedMesh = null; collider.convex = convex; collider.sharedMesh = mesh; collider.isTrigger = trigger;
                return ComponentHandle(record, collider, null, mesh);
            }
            catch
            {
                if (collider != null) { collider.sharedMesh = null; EntityService.DestroyObject(collider); }
                EntityService.DestroyObject(mesh);
                throw;
            }
        }

        /// <summary>Validates all requested native motion modes before writing joint configuration.</summary>
        private static void ConfigureJointAxes(ConfigurableJoint joint, Table options)
        {
            Keys(options, "x", "y", "z", "angularX", "angularY", "angularZ");
            ConfigurableJointMotion Read(string name, ConfigurableJointMotion previous) => options.Get(name).IsNil() ? previous : EnumValue<ConfigurableJointMotion>(options.Get(name));
            var x = Read("x", joint.xMotion); var y = Read("y", joint.yMotion); var z = Read("z", joint.zMotion);
            var ax = Read("angularX", joint.angularXMotion); var ay = Read("angularY", joint.angularYMotion); var az = Read("angularZ", joint.angularZMotion);
            joint.xMotion = x; joint.yMotion = y; joint.zMotion = z;
            joint.angularXMotion = ax; joint.angularYMotion = ay; joint.angularZMotion = az;
        }

        /// <summary>Applies bounded native linear and angular limits with independent spring settings.</summary>
        private static void ConfigureJointLimits(ConfigurableJoint joint, Table options)
        {
            Keys(options, "linear", "lowX", "highX", "angularY", "angularZ", "linearSpring", "angularXSpring", "angularYZSpring");
            SoftJointLimit Limit(string name, SoftJointLimit prior, float min, float max)
            {
                if (options.Get(name).IsNil()) return prior;
                var row = Table(options.Get(name)); Keys(row, "limit", "bounce", "contactDistance");
                prior.limit = Range(row.Get("limit"), min, max);
                prior.bounciness = Optional(row, "bounce", prior.bounciness, 0, 1);
                prior.contactDistance = Optional(row, "contactDistance", prior.contactDistance, 0, Math.Max(Math.Abs(min), Math.Abs(max)));
                return prior;
            }
            SoftJointLimitSpring Spring(string name, SoftJointLimitSpring prior)
            {
                if (options.Get(name).IsNil()) return prior;
                var row = Table(options.Get(name)); Keys(row, "spring", "damping");
                return new SoftJointLimitSpring { spring = Range(row.Get("spring"), 0, 1000000), damper = Range(row.Get("damping"), 0, 1000000) };
            }
            var linear = Limit("linear", joint.linearLimit, 0, 10000);
            var low = Limit("lowX", joint.lowAngularXLimit, -180, 180);
            var high = Limit("highX", joint.highAngularXLimit, -180, 180);
            var y = Limit("angularY", joint.angularYLimit, 0, 180);
            var z = Limit("angularZ", joint.angularZLimit, 0, 180);
            var ls = Spring("linearSpring", joint.linearLimitSpring);
            var xs = Spring("angularXSpring", joint.angularXLimitSpring);
            var ys = Spring("angularYZSpring", joint.angularYZLimitSpring);
            if (low.limit > high.limit) throw new ArgumentException("Inverted angular X limits.");
            joint.linearLimit = linear; joint.lowAngularXLimit = low; joint.highAngularXLimit = high;
            joint.angularYLimit = y; joint.angularZLimit = z;
            joint.linearLimitSpring = ls; joint.angularXLimitSpring = xs; joint.angularYZLimitSpring = ys;
        }
    }
}
