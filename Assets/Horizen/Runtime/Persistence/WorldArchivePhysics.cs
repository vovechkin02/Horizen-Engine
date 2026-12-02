using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Lifetimes;
using Horizen.Entities;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Persistence
{
    /// <summary>Portable state for a single ordinary rigidbody and simple generated colliders.</summary>
    internal static class WorldArchivePhysics
    {
        internal static DynValue Capture(Script script, GameObject root)
        {
            var body = root.GetComponent<Rigidbody>();
            var two = root.GetComponent<Rigidbody2D>();
            if (body == null && two == null) return DynValue.Nil;
            var row = new Table(script);
            void Set(string name, float value) => row.Set(name, DynValue.NewNumber(value));
            void Flag(string name, bool value) => row.Set(name, DynValue.NewBoolean(value));
            if (body != null)
            {
                row.Set("kind", DynValue.NewString("3d"));
                Set("mass", body.mass); Set("linearDamping", body.linearDamping); Set("angularDamping", body.angularDamping);
                Set("constraints", (int)body.constraints); Flag("kinematic", body.isKinematic); Flag("gravity", body.useGravity);
                Flag("collisions", body.detectCollisions); Flag("sleeping", body.IsSleeping());
                row.Set("velocity", Vector(script, body.isKinematic ? Vector3.zero : body.linearVelocity));
                row.Set("angularVelocity", Vector(script, body.isKinematic ? Vector3.zero : body.angularVelocity));
            }
            else
            {
                row.Set("kind", DynValue.NewString("2d"));
                Set("mass", two.mass); Set("linearDamping", two.linearDamping); Set("angularDamping", two.angularDamping);
                Set("constraints", (int)two.constraints); Set("bodyType", (int)two.bodyType); Set("gravityScale", two.gravityScale);
                Flag("simulated", two.simulated); Flag("autoMass", two.useAutoMass); Flag("sleeping", two.IsSleeping());
                row.Set("velocity", Vector(script, new Vector3(two.linearVelocity.x, two.linearVelocity.y, 0)));
                Set("angularVelocity", two.angularVelocity);
            }
            return DynValue.NewTable(row);
        }

        internal static void Validate(DynValue value)
        {
            if (value.IsNil()) return;
            var row = Table(value);
            var kind = String(row.Get("kind"));
            if (kind == "3d")
            {
                Keys(row, "kind", "mass", "linearDamping", "angularDamping", "constraints", "kinematic", "gravity", "collisions", "sleeping", "velocity", "angularVelocity");
                var flags = Int(row.Get("constraints"), 0, 126);
                if ((flags & ~(int)RigidbodyConstraints.FreezeAll) != 0) throw new ArgumentException("Invalid 3D constraints.");
                Boolean(row.Get("kinematic")); Boolean(row.Get("gravity")); Boolean(row.Get("collisions"));
                Vector(row.Get("angularVelocity"));
            }
            else if (kind == "2d")
            {
                Keys(row, "kind", "mass", "linearDamping", "angularDamping", "constraints", "bodyType", "gravityScale", "simulated", "autoMass", "sleeping", "velocity", "angularVelocity");
                Int(row.Get("constraints"), 0, 7); Int(row.Get("bodyType"), 0, 2);
                Boolean(row.Get("simulated")); Boolean(row.Get("autoMass")); Number(row.Get("gravityScale")); Number(row.Get("angularVelocity"));
            }
            else throw new ArgumentException("Unsupported body kind.");
            Range(row.Get("mass"), 0.0001f, 1000000); Range(row.Get("linearDamping"), 0, 10000); Range(row.Get("angularDamping"), 0, 10000);
            Boolean(row.Get("sleeping")); Vector(row.Get("velocity"));
        }

        /// <summary>Disables simulation while restoring a candidate; restores momentum only after final placement.</summary>
        internal static void Prepare(GameObject root, DynValue value, bool generated)
        {
            var body = root.GetComponent<Rigidbody>(); var two = root.GetComponent<Rigidbody2D>();
            if (value.IsNil())
            {
                if (body != null || two != null) throw new InvalidOperationException("Prefab body layout changed.");
                return;
            }
            var row = Table(value);
            if (String(row.Get("kind")) == "3d")
            {
                if (two != null || body == null && !generated) throw new InvalidOperationException("3D body layout mismatch.");
                if (body == null) body = root.AddComponent<Rigidbody>();
                body.detectCollisions = false; body.isKinematic = true;
                body.mass = Number(row.Get("mass")); body.linearDamping = Number(row.Get("linearDamping")); body.angularDamping = Number(row.Get("angularDamping"));
                body.constraints = (RigidbodyConstraints)Int(row.Get("constraints"), 0, 126); body.useGravity = Boolean(row.Get("gravity"));
            }
            else
            {
                if (body != null || two == null && !generated) throw new InvalidOperationException("2D body layout mismatch.");
                if (two == null) two = root.AddComponent<Rigidbody2D>();
                two.simulated = false; two.bodyType = (RigidbodyType2D)Int(row.Get("bodyType"), 0, 2);
                two.useAutoMass = Boolean(row.Get("autoMass")); if (!two.useAutoMass) two.mass = Number(row.Get("mass"));
                two.linearDamping = Number(row.Get("linearDamping")); two.angularDamping = Number(row.Get("angularDamping"));
                two.constraints = (RigidbodyConstraints2D)Int(row.Get("constraints"), 0, 7); two.gravityScale = Number(row.Get("gravityScale"));
            }
        }

        internal static void Finish(GameObject root, DynValue value)
        {
            if (value.IsNil()) return;
            var row = Table(value);
            var velocity = Vector(row.Get("velocity"));
            if (String(row.Get("kind")) == "3d")
            {
                var body = root.GetComponent<Rigidbody>();
                body.position = root.transform.position; body.rotation = root.transform.rotation;
                body.isKinematic = Boolean(row.Get("kinematic")); body.detectCollisions = Boolean(row.Get("collisions"));
                if (!body.isKinematic)
                {
                    body.linearVelocity = velocity; body.angularVelocity = Vector(row.Get("angularVelocity"));
                    if (Boolean(row.Get("sleeping"))) body.Sleep(); else body.WakeUp();
                }
            }
            else
            {
                var body = root.GetComponent<Rigidbody2D>();
                body.position = root.transform.position; body.rotation = root.transform.eulerAngles.z;
                body.simulated = Boolean(row.Get("simulated"));
                if (body.bodyType != RigidbodyType2D.Static)
                {
                    body.linearVelocity = new Vector2(velocity.x, velocity.y); body.angularVelocity = Number(row.Get("angularVelocity"));
                    if (Boolean(row.Get("sleeping"))) body.Sleep(); else body.WakeUp();
                }
            }
        }

        internal static bool SimpleCollider(Component value) => value is BoxCollider || value is SphereCollider || value is CapsuleCollider || value is BoxCollider2D || value is CircleCollider2D || value is CapsuleCollider2D || value is PolygonCollider2D || value is EdgeCollider2D || value is MeshCollider;

        internal static DynValue CaptureColliders(Script script, GameObject root)
        {
            var rows = new Table(script); var index = 0;
            foreach (var component in root.GetComponents<Component>())
            {
                if (!SimpleCollider(component)) continue;
                if (++index > 16) throw new InvalidOperationException("Too many generated colliders.");
                var row = new Table(script);
                void Set(string name, float value) => row.Set(name, DynValue.NewNumber(value));
                void Vec(string name, Vector3 value) => row.Set(name, Vector(script, value));
                if (component is Collider collider)
                {
                    if (collider.sharedMaterial != null) row.Set("material", CaptureMaterial(script, collider.sharedMaterial));
                    row.Set("trigger", DynValue.NewBoolean(collider.isTrigger)); row.Set("enabled", DynValue.NewBoolean(collider.enabled));
                    if (collider is BoxCollider box) { row.Set("kind", DynValue.NewString("box")); Vec("center", box.center); Vec("size", box.size); }
                    else if (collider is SphereCollider sphere) { row.Set("kind", DynValue.NewString("sphere")); Vec("center", sphere.center); Set("radius", sphere.radius); }
                    else if (collider is CapsuleCollider capsule) { row.Set("kind", DynValue.NewString("capsule")); Vec("center", capsule.center); Set("radius", capsule.radius); Set("height", capsule.height); Set("direction", capsule.direction); }
                    else if (collider is MeshCollider mesh)
                    {
                        if (!mesh.convex || mesh.sharedMesh == null || !mesh.sharedMesh.isReadable || mesh.sharedMesh.vertexCount > 255 || mesh.sharedMesh.subMeshCount != 1) throw new InvalidOperationException("Portable generated mesh requires readable bounded convex geometry.");
                        var points = new Table(script); var indices = new Table(script);
                        foreach (var point in mesh.sharedMesh.vertices) points.Set(points.Length + 1, Vector(script, point));
                        foreach (var triangle in mesh.sharedMesh.triangles) indices.Set(indices.Length + 1, DynValue.NewNumber(triangle + 1));
                        row.Set("kind", DynValue.NewString("mesh")); Vec("center", Vector3.zero); row.Set("vertices", DynValue.NewTable(points)); row.Set("triangles", DynValue.NewTable(indices));
                    }
                }
                else if (component is Collider2D collider2D)
                {
                    if (collider2D.sharedMaterial != null)
                    {
                        var material = new Table(script); material.Set("friction", DynValue.NewNumber(collider2D.sharedMaterial.friction)); material.Set("bounce", DynValue.NewNumber(collider2D.sharedMaterial.bounciness));
                        row.Set("material", DynValue.NewTable(material));
                    }
                    row.Set("trigger", DynValue.NewBoolean(collider2D.isTrigger)); row.Set("enabled", DynValue.NewBoolean(collider2D.enabled));
                    Vec("center", collider2D.offset);
                    if (collider2D is BoxCollider2D box) { row.Set("kind", DynValue.NewString("box2d")); Vec("size", box.size); }
                    else if (collider2D is CircleCollider2D circle) { row.Set("kind", DynValue.NewString("circle2d")); Set("radius", circle.radius); }
                    else if (collider2D is CapsuleCollider2D capsule2D) { row.Set("kind", DynValue.NewString("capsule2d")); Vec("size", capsule2D.size); Set("direction", (int)capsule2D.direction); }
                    else if (collider2D is PolygonCollider2D polygon)
                    {
                        if (polygon.pathCount != 1) throw new InvalidOperationException("Archive supports single-path polygons only.");
                        row.Set("kind", DynValue.NewString("polygon2d")); row.Set("points", Points(script, polygon.GetPath(0)));
                    }
                    else if (collider2D is EdgeCollider2D edge)
                    {
                        if (edge.useAdjacentStartPoint || edge.useAdjacentEndPoint || edge.edgeRadius != 0) throw new InvalidOperationException("Extended edge configuration requires explicit reconstruction.");
                        row.Set("kind", DynValue.NewString("edge2d")); row.Set("points", Points(script, edge.points));
                    }
                }
                rows.Set(index, DynValue.NewTable(row));
            }
            return DynValue.NewTable(rows);
        }

        internal static void ValidateColliders(Table rows)
        {
            WorldArchiveService.Dense(rows, 16);
            for (var i = 1; i <= rows.Length; i++)
            {
                var row = Table(rows.Get(i)); var kind = String(row.Get("kind"));
                Boolean(row.Get("enabled")); Boolean(row.Get("trigger")); Vector(row.Get("center"));
                if (kind == "box" || kind == "box2d")
                {
                    Keys(row, "kind", "enabled", "trigger", "center", "size", "material"); var size = Vector(row.Get("size"));
                    if (size.x <= 0 || size.y <= 0 || kind == "box" && size.z <= 0) throw new ArgumentException("Invalid collider size.");
                }
                else if (kind == "sphere" || kind == "circle2d") { Keys(row, "kind", "enabled", "trigger", "center", "radius", "material"); Range(row.Get("radius"), 0.0001f, 100000); }
                else if (kind == "capsule")
                {
                    Keys(row, "kind", "enabled", "trigger", "center", "radius", "height", "direction", "material");
                    var radius = Range(row.Get("radius"), 0.0001f, 100000);
                    var height = Range(row.Get("height"), 0.0001f, 100000);
                    if (height < radius * 2) throw new ArgumentException("Capsule height must be at least its diameter.");
                    Int(row.Get("direction"), 0, 2);
                }
                else if (kind == "mesh")
                {
                    Keys(row, "kind", "enabled", "trigger", "center", "vertices", "triangles", "material");
                    if (Vector(row.Get("center")) != Vector3.zero) throw new ArgumentException("Mesh collider has no center offset.");
                    ReadMesh(row);
                }
                else if (kind == "capsule2d")
                {
                    Keys(row, "kind", "enabled", "trigger", "center", "size", "direction", "material"); var size = Vector(row.Get("size"));
                    if (size.x <= 0 || size.y <= 0) throw new ArgumentException("Invalid capsule size."); Int(row.Get("direction"), 0, 1);
                }
                else if (kind == "polygon2d" || kind == "edge2d")
                {
                    Keys(row, "kind", "enabled", "trigger", "center", "points", "material");
                    var points = Table(row.Get("points")); WorldArchiveService.Dense(points, 64);
                    if (points.Length < (kind == "polygon2d" ? 3 : 2)) throw new ArgumentException("Too few collider points.");
                    var unique = new HashSet<Vector3>(); foreach (var point in points.Pairs) { var v = Vector(point.Value); if (v.z != 0 || !unique.Add(v)) throw new ArgumentException("Invalid collider points."); }
                }
                else throw new ArgumentException("Unsupported generated collider.");
                if (!row.Get("material").IsNil()) ValidateMaterial(Table(row.Get("material")), kind.EndsWith("2d", StringComparison.Ordinal));
            }
        }

        internal static void BuildColliders(GameObject root, Table rows, ResourceScope owner)
        {
            for (var i = 1; i <= rows.Length; i++)
            {
                var row = Table(rows.Get(i)); var center = Vector(row.Get("center")); var kind = String(row.Get("kind"));
                Collider collider = null; Collider2D two = null;
                switch (kind)
                {
                    case "box": var box = root.AddComponent<BoxCollider>(); box.center = center; box.size = Vector(row.Get("size")); collider = box; break;
                    case "sphere": var sphere = root.AddComponent<SphereCollider>(); sphere.center = center; sphere.radius = Number(row.Get("radius")); collider = sphere; break;
                    case "capsule": var capsule = root.AddComponent<CapsuleCollider>(); capsule.center = center; capsule.radius = Number(row.Get("radius")); capsule.height = Number(row.Get("height")); capsule.direction = Int(row.Get("direction"), 0, 2); collider = capsule; break;
                    case "box2d": var box2d = root.AddComponent<BoxCollider2D>(); box2d.offset = center; box2d.size = Vector(row.Get("size")); two = box2d; break;
                    case "circle2d": var circle = root.AddComponent<CircleCollider2D>(); circle.offset = center; circle.radius = Number(row.Get("radius")); two = circle; break;
                    case "mesh":
                        var geometry = ReadMesh(row); var mesh = new Mesh { name = "Horizen Archive Collider", hideFlags = HideFlags.DontSave };
                        owner.Track(new OwnedAsset(mesh)); mesh.vertices = geometry.Vertices; mesh.triangles = geometry.Indices; mesh.RecalculateBounds();
                        var meshCollider = root.AddComponent<MeshCollider>(); meshCollider.convex = true; meshCollider.sharedMesh = mesh; collider = meshCollider; break;
                    case "capsule2d": var capsule2D = root.AddComponent<CapsuleCollider2D>(); capsule2D.offset = center; capsule2D.size = Vector(row.Get("size")); capsule2D.direction = (CapsuleDirection2D)Int(row.Get("direction"), 0, 1); two = capsule2D; break;
                    case "polygon2d": var polygon = root.AddComponent<PolygonCollider2D>(); polygon.offset = center; polygon.pathCount = 1; polygon.SetPath(0, ReadPoints(row.Get("points").Table)); two = polygon; break;
                    case "edge2d": var edge = root.AddComponent<EdgeCollider2D>(); edge.offset = center; edge.points = ReadPoints(row.Get("points").Table); two = edge; break;
                }
                if (collider != null) { collider.isTrigger = Boolean(row.Get("trigger")); collider.enabled = Boolean(row.Get("enabled")); }
                if (two != null) { two.isTrigger = Boolean(row.Get("trigger")); two.enabled = Boolean(row.Get("enabled")); }
                if (!row.Get("material").IsNil())
                {
                    var material = row.Get("material").Table;
                    if (collider != null)
                    {
                        var native = new PhysicsMaterial("Horizen Archive Surface") { staticFriction = Number(material.Get("static")), dynamicFriction = Number(material.Get("dynamic")), bounciness = Number(material.Get("bounce")), frictionCombine = (PhysicsMaterialCombine)Int(material.Get("frictionCombine"), 0, 3), bounceCombine = (PhysicsMaterialCombine)Int(material.Get("bounceCombine"), 0, 3) };
                        owner.Track(new OwnedAsset(native)); collider.sharedMaterial = native;
                    }
                    else
                    {
                        var native = new PhysicsMaterial2D("Horizen Archive Surface") { friction = Number(material.Get("friction")), bounciness = Number(material.Get("bounce")) };
                        owner.Track(new OwnedAsset(native)); two.sharedMaterial = native;
                    }
                }
            }
        }
        private static (Vector3[] Vertices, int[] Indices) ReadMesh(Table row)
        {
            var vertices = Table(row.Get("vertices")); var triangles = Table(row.Get("triangles"));
            WorldArchiveService.Dense(vertices, 255); WorldArchiveService.Dense(triangles, 765);
            if (vertices.Length < 4 || triangles.Length < 3 || triangles.Length % 3 != 0) throw new ArgumentException("Invalid convex mesh geometry.");
            var points = new Vector3[vertices.Length]; var indices = new int[triangles.Length];
            for (var i = 0; i < points.Length; i++) { points[i] = Vector(vertices.Get(i + 1)); if (points[i].sqrMagnitude > 1e8f) throw new ArgumentException("Mesh point outside bounds."); }
            for (var i = 0; i < indices.Length; i++) indices[i] = Int(triangles.Get(i + 1), 1, points.Length) - 1;
            for (var i = 0; i < indices.Length; i += 3)
                if (Vector3.Cross(points[indices[i + 1]] - points[indices[i]], points[indices[i + 2]] - points[indices[i]]).sqrMagnitude < 1e-12f) throw new ArgumentException("Degenerate mesh triangle.");
            var origin = points[indices[0]]; var normal = Vector3.Cross(points[indices[1]] - origin, points[indices[2]] - origin).normalized;
            if (!points.Any(point => Mathf.Abs(Vector3.Dot(point - origin, normal)) > 0.0001f)) throw new ArgumentException("Convex mesh requires noncoplanar points.");
            return (points, indices);
        }

        private static DynValue Points(Script script, Vector2[] points)
        {
            var result = new Table(script);
            foreach (var point in points) result.Set(result.Length + 1, Vector(script, new Vector3(point.x, point.y, 0)));
            return DynValue.NewTable(result);
        }

        private static Vector2[] ReadPoints(Table rows)
        {
            var points = new Vector2[rows.Length];
            for (var i = 0; i < points.Length; i++) { var value = Vector(rows.Get(i + 1)); points[i] = new Vector2(value.x, value.y); }
            return points;
        }

        private static DynValue CaptureMaterial(Script script, PhysicsMaterial material)
        {
            var row = new Table(script); row.Set("static", DynValue.NewNumber(material.staticFriction)); row.Set("dynamic", DynValue.NewNumber(material.dynamicFriction));
            row.Set("bounce", DynValue.NewNumber(material.bounciness)); row.Set("frictionCombine", DynValue.NewNumber((int)material.frictionCombine)); row.Set("bounceCombine", DynValue.NewNumber((int)material.bounceCombine));
            return DynValue.NewTable(row);
        }

        private static void ValidateMaterial(Table row, bool twoD)
        {
            if (twoD) { Keys(row, "friction", "bounce"); Range(row.Get("friction"), 0, 1); }
            else
            {
                Keys(row, "static", "dynamic", "bounce", "frictionCombine", "bounceCombine"); Range(row.Get("static"), 0, 1); Range(row.Get("dynamic"), 0, 1);
                Int(row.Get("frictionCombine"), 0, 3); Int(row.Get("bounceCombine"), 0, 3);
            }
            Range(row.Get("bounce"), 0, 1);
        }

        private sealed class OwnedAsset : IDisposable
        {
            private UnityEngine.Object material;
            internal OwnedAsset(UnityEngine.Object material) => this.material = material;
            public void Dispose() { if (material != null) EntityService.DestroyObject(material); material = null; }
        }
    }
}
