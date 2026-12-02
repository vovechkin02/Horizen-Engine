using System;
using System.Linq;
using System.Collections.Generic;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Networking;
using Horizen.Presentation;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Horizen.Entities.LuaValues;
using NativePhysics2D = UnityEngine.Physics2D;

namespace Horizen.Gameplay.Physics
{
    /// <summary>Scoped 2D simulation, native joints and isolated local physics scenes.</summary>
    internal sealed partial class PhysicsExtensions
    {
        private const int Limit = 256;
        private readonly Script script;
        private readonly EntityService entities;
        private readonly Func<CallbackArguments, int, ResourceScope> scope;
        private readonly RaycastHit2D[] hits = new RaycastHit2D[Limit + 1];
        private readonly Collider2D[] overlaps = new Collider2D[Limit + 1];
        private readonly RaycastHit[] hits3D = new RaycastHit[Limit + 1];
        private static readonly HashSet<Scene> worlds = new HashSet<Scene>();
        internal bool HasWorlds { get { worlds.RemoveWhere(scene => !scene.IsValid() || !scene.isLoaded); return worlds.Count != 0; } }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetWorlds() => worlds.Clear();

        internal PhysicsExtensions(Script script, EntityService entities, Func<CallbackArguments, int, ResourceScope> scope)
        {
            this.script = script;
            this.entities = entities;
            this.scope = scope;
        }

        internal void Register()
        {
            var module = new Table(script);
            script.Globals.Set("Physics2D", DynValue.NewTable(module));
            RegisterQueries(module, () => NativePhysics2D.defaultPhysicsScene);
            Bind(module, "syncTransforms", 0, 0, a => { NativePhysics2D.SyncTransforms(); return DynValue.Nil; });
            Bind(module, "getGravity", 0, 0, a => Value(NativePhysics2D.gravity));
            Bind(module, "getBody", 1, 1, a => Body(entities.Resolve(a[0]), null));
            Bind(module, "createBody", 1, 2, a => Body(entities.Resolve(a[0]), a.Count == 2 ? Table(a[1]) : new Table(script)));
            Bind(module, "addCollider", 3, 3, a => Collider(entities.Resolve(a[0]), String(a[1]), Table(a[2])));
            Bind(module, "createJoint", 3, 3, a => Joint(entities.Resolve(a[0]), String(a[1]), Table(a[2]), true));
            var physics = Table(script.Globals.Get("Physics"));
            Bind(physics, "createJoint", 3, 3, a => Joint(entities.Resolve(a[0]), String(a[1]), Table(a[2]), false));
            RegisterAdvanced(physics, module);
            Bind(physics, "hasLocalWorlds", 0, 0, a => DynValue.NewBoolean(HasWorlds));
            Bind(physics, "createWorld", 1, 2, a => World(String(a[0]), scope(a, 1)));
        }

        private static Vector2 Vec(DynValue value)
        {
            var t = Table(value);
            var v = new Vector2(Number(t.Get("x")), Number(t.Get("y")));
            if (v.sqrMagnitude > 1e12f) throw new ArgumentException("Vector outside physics limits.");
            return v;
        }
        private DynValue Value(Vector2 value)
        {
            var t = new Table(script);
            t.Set("x", DynValue.NewNumber(value.x));
            t.Set("y", DynValue.NewNumber(value.y));
            return DynValue.NewTable(t);
        }
        private static Vector2 Direction(DynValue value)
        {
            var v = Vec(value);
            if (v.sqrMagnitude < 1e-8f) throw new ArgumentException("Expected nonzero direction.");
            return v.normalized;
        }
        private static ContactFilter2D Filter(CallbackArguments a, int i)
        {
            var filter = new ContactFilter2D { useTriggers = a.Count > i + 1 && Boolean(a[i + 1]) };
            filter.SetLayerMask(a.Count > i ? StageNineValues.Integer(a[i], int.MinValue, int.MaxValue) : NativePhysics2D.DefaultRaycastLayers);
            return filter;
        }
        private DynValue Hit(RaycastHit2D hit)
        {
            var t = new Table(script);
            t.Set("entity", entities.Wrap(hit.collider.gameObject));
            t.Set("body", hit.rigidbody == null ? DynValue.Nil : entities.Wrap(hit.rigidbody.gameObject));
            t.Set("point", Value(hit.point)); t.Set("normal", Value(hit.normal));
            t.Set("distance", DynValue.NewNumber(hit.distance));
            return DynValue.NewTable(t);
        }
        private DynValue Hits(int count, bool first)
        {
            if (count > Limit) throw new InvalidOperationException("2D physics result limit exceeded.");
            var sorted = hits.Take(count).OrderBy(h => h.distance).ThenBy(h => h.collider.GetEntityId());
            if (first) return count == 0 ? DynValue.Nil : Hit(sorted.First());
            var list = new Table(script); var index = 0;
            foreach (var hit in sorted) list.Set(++index, Hit(hit));
            return DynValue.NewTable(list);
        }
        private DynValue Overlaps(int count)
        {
            if (count > Limit) throw new InvalidOperationException("2D overlap limit exceeded.");
            var list = new Table(script); var index = 0;
            foreach (var collider in overlaps.Take(count).OrderBy(c => c.GetEntityId()))
            {
                var t = new Table(script);
                t.Set("entity", entities.Wrap(collider.gameObject));
                t.Set("isTrigger", DynValue.NewBoolean(collider.isTrigger));
                list.Set(++index, DynValue.NewTable(t));
            }
            return DynValue.NewTable(list);
        }
        private void RegisterQueries(Table module, Func<PhysicsScene2D> scene)
        {
            Bind(module, "raycast", 3, 5, a => Hits(scene().Raycast(Vec(a[0]), Direction(a[1]), StageNineValues.Positive(a[2], 1000000), Filter(a, 3), hits), true));
            Bind(module, "raycastAll", 3, 5, a => Hits(scene().Raycast(Vec(a[0]), Direction(a[1]), StageNineValues.Positive(a[2], 1000000), Filter(a, 3), hits), false));
            Bind(module, "linecast", 2, 4, a => Hits(scene().Linecast(Vec(a[0]), Vec(a[1]), Filter(a, 2), hits), true));
            Bind(module, "circleCast", 4, 6, a => Hits(scene().CircleCast(Vec(a[0]), StageNineValues.Positive(a[1], 10000), Direction(a[2]), StageNineValues.Positive(a[3], 1000000), Filter(a, 4), hits), true));
            Bind(module, "boxCast", 5, 7, a => Hits(scene().BoxCast(Vec(a[0]), Size(a[1]), Number(a[2]), Direction(a[3]), StageNineValues.Positive(a[4], 1000000), Filter(a, 5), hits), true));
            Bind(module, "capsuleCast", 6, 8, a => Hits(scene().CapsuleCast(Vec(a[0]), Size(a[1]), EnumValue<CapsuleDirection2D>(a[2]), Number(a[3]), Direction(a[4]), StageNineValues.Positive(a[5], 1000000), Filter(a, 6), hits), true));
            Bind(module, "overlapCapsule", 4, 6, a => Overlaps(scene().OverlapCapsule(Vec(a[0]), Size(a[1]), EnumValue<CapsuleDirection2D>(a[2]), Number(a[3]), Filter(a, 4), overlaps)));
            Bind(module, "overlapCircle", 2, 4, a => Overlaps(scene().OverlapCircle(Vec(a[0]), StageNineValues.Positive(a[1], 10000), Filter(a, 2), overlaps)));
            Bind(module, "overlapBox", 3, 5, a => Overlaps(scene().OverlapBox(Vec(a[0]), Size(a[1]), Number(a[2]), Filter(a, 3), overlaps)));
        }
        private static Vector2 Size(DynValue value)
        {
            var v = Vec(value);
            if (v.x <= 0 || v.y <= 0 || v.x > 10000 || v.y > 10000) throw new ArgumentException("Invalid collider dimensions.");
            return v;
        }
        private static void Writable(EntityRecord record)
        {
            if (!record.Alive || !record.Owned) throw new InvalidOperationException("A live engine-owned entity is required.");
            NetworkAuthority.RequireScriptMutation(record);
            if (record.Object.GetComponentInParent<UltimateCharacterLocomotion>(true) != null || record.Object.GetComponentInChildren<UltimateCharacterLocomotion>(true) != null)
                throw new InvalidOperationException("Use UCC character controls.");
        }
        private static T EnumValue<T>(DynValue v) where T : struct, Enum
        {
            if (!Enum.TryParse<T>(String(v), true, out var result) || !Enum.IsDefined(typeof(T), result)) throw new ArgumentException("Invalid enum value.");
            return result;
        }
        private DynValue Body(EntityRecord record, Table options)
        {
            var body = record.Object.GetComponent<Rigidbody2D>();
            if (options != null)
            {
                ExecutionPolicy.RequireAllocation(record.Scope);
                Writable(record);
                if (body != null || record.Object.GetComponent<Rigidbody>() != null || record.Object.GetComponent<ArticulationBody>() != null) throw new InvalidOperationException("Entity already has a rigidbody.");
                PresentationResources.Keys(options, "type", "mass", "gravityScale", "linearDamping", "angularDamping");
                var type = options.Get("type").IsNil() ? RigidbodyType2D.Dynamic : EnumValue<RigidbodyType2D>(options.Get("type"));
                var mass = PresentationResources.Optional(options, "mass", 1, 0.001f, 100000);
                var gravity = PresentationResources.Optional(options, "gravityScale", 1, -100, 100);
                var linear = PresentationResources.Optional(options, "linearDamping", 0, 0, 1000);
                var angular = PresentationResources.Optional(options, "angularDamping", 0.05f, 0, 1000);
                body = record.Object.AddComponent<Rigidbody2D>();
                body.bodyType = type; body.mass = mass; body.gravityScale = gravity; body.linearDamping = linear; body.angularDamping = angular;
            }
            if (body == null) return DynValue.Nil;
            var t = new Table(script);
            void Method(string name, int count, Func<CallbackArguments, DynValue> run, bool write = false)
            {
                Bind(t, name, count + 1, count + 1, a =>
                {
                    if (a[0].Type != DataType.Table || a[0].Table != t || !record.Alive || body == null) throw new InvalidOperationException("Invalid 2D body handle.");
                    if (write) { ExecutionPolicy.RequireOwnership(record.Scope); Writable(record); }
                    return run(a);
                });
            }
            DynValue Done(Action run) { run(); return DynValue.Nil; }
            void Dynamic() { if (body.bodyType != RigidbodyType2D.Dynamic) throw new InvalidOperationException("Dynamic body required."); }
            Method("getPosition", 0, a => Value(body.position));
            Method("getVelocity", 0, a => Value(body.linearVelocity));
            Method("getRotation", 0, a => DynValue.NewNumber(body.rotation));
            Method("getAngularVelocity", 0, a => DynValue.NewNumber(body.angularVelocity));
            Method("getMass", 0, a => DynValue.NewNumber(body.mass));
            Method("getType", 0, a => DynValue.NewString(body.bodyType.ToString()));
            Method("setType", 1, a => Done(() => body.bodyType = EnumValue<RigidbodyType2D>(a[1])), true);
            Method("setVelocity", 1, a => Done(() => { Dynamic(); body.linearVelocity = Vec(a[1]); }), true);
            Method("setAngularVelocity", 1, a => Done(() => { Dynamic(); body.angularVelocity = PresentationResources.Range(a[1], -100000, 100000); }), true);
            Method("setGravityScale", 1, a => Done(() => body.gravityScale = PresentationResources.Range(a[1], -100, 100)), true);
            Method("addForce", 2, a => Done(() => { Dynamic(); body.AddForce(Vec(a[1]), EnumValue<ForceMode2D>(a[2])); }), true);
            Method("addTorque", 2, a => Done(() => { Dynamic(); body.AddTorque(PresentationResources.Range(a[1], -100000, 100000), EnumValue<ForceMode2D>(a[2])); }), true);
            Method("movePosition", 1, a => Done(() => { if (body.bodyType != RigidbodyType2D.Kinematic) throw new InvalidOperationException("Kinematic body required."); body.MovePosition(Vec(a[1])); }), true);
            Method("moveRotation", 1, a => Done(() => { if (body.bodyType != RigidbodyType2D.Kinematic) throw new InvalidOperationException("Kinematic body required."); body.MoveRotation(Number(a[1])); }), true);
            Method("sleep", 0, a => Done(body.Sleep), true);
            Method("wake", 0, a => Done(body.WakeUp), true);
            return DynValue.NewTable(t);
        }
        private DynValue Collider(EntityRecord record, string kind, Table options)
        {
            ExecutionPolicy.RequireAllocation(record.Scope);
            Writable(record);
            PresentationResources.Keys(options, "size", "radius", "offset", "trigger", "points");
            if (record.Object.GetComponents<Collider2D>().Length >= 16) throw new InvalidOperationException("Collider capacity exceeded.");
            var offset = options.Get("offset").IsNil() ? Vector2.zero : Vec(options.Get("offset"));
            var trigger = PresentationResources.OptionalBool(options, "trigger", false);
            Collider2D collider;
            if (kind == "circle")
            {
                var radius = PresentationResources.Optional(options, "radius", 0.5f, 0.001f, 10000);
                var c = record.Object.AddComponent<CircleCollider2D>(); c.radius = radius; collider = c;
            }
            else if (kind == "box" || kind == "capsule")
            {
                var size = options.Get("size").IsNil() ? Vector2.one : Size(options.Get("size"));
                if (kind == "box") { var c = record.Object.AddComponent<BoxCollider2D>(); c.size = size; collider = c; }
                else { var c = record.Object.AddComponent<CapsuleCollider2D>(); c.size = size; collider = c; }
            }
            else if (kind == "polygon" || kind == "edge")
            {
                var list = Table(options.Get("points"));
                if (list.MetaTable != null || list.Length < (kind == "polygon" ? 3 : 2) || list.Length > 64 || list.Pairs.Count() != list.Length) throw new ArgumentException("Invalid collider point array.");
                var points = new Vector2[list.Length];
                for (var i = 0; i < points.Length; i++) points[i] = Vec(list.Get(i + 1));
                if (points.Distinct().Count() != points.Length) throw new ArgumentException("Duplicate collider points.");
                if (kind == "polygon") { var c = record.Object.AddComponent<PolygonCollider2D>(); c.points = points; collider = c; }
                else { var c = record.Object.AddComponent<EdgeCollider2D>(); c.points = points; collider = c; }
            }
            else throw new ArgumentException("Unsupported 2D collider type.");
            collider.offset = offset; collider.isTrigger = trigger;
            return ComponentHandle(record, collider, null);
        }
        private DynValue Joint(EntityRecord record, string kind, Table options, bool twoD)
        {
            ExecutionPolicy.RequireAllocation(record.Scope);
            Writable(record);
            PresentationResources.Keys(options, "connected", "anchor", "connectedAnchor", "axis", "breakForce", "breakTorque", "collision", "distance", "spring", "damping", "linearMotion", "angularMotion");
            var connected = options.Get("connected").IsNil() ? null : entities.Resolve(options.Get("connected"));
            if (connected != null)
            {
                ExecutionPolicy.RequireOwnership(connected.Scope);
                Writable(connected);
                if (connected == record || connected.Object.scene != record.Object.scene) throw new InvalidOperationException("Joint requires distinct bodies in the same scene.");
            }
            var force = PresentationResources.Optional(options, "breakForce", 1000000, 0, 1000000);
            var torque = PresentationResources.Optional(options, "breakTorque", 1000000, 0, 1000000);
            var collision = PresentationResources.OptionalBool(options, "collision", false);
            Component joint;
            if (twoD)
            {
                if (record.Object.GetComponent<Rigidbody2D>() == null || connected != null && connected.Object.GetComponent<Rigidbody2D>() == null) throw new InvalidOperationException("2D bodies required.");
                if (record.Object.GetComponents<Joint2D>().Length >= 16) throw new InvalidOperationException("Joint capacity exceeded.");
                var anchor = options.Get("anchor").IsNil() ? Vector2.zero : Vec(options.Get("anchor"));
                var other = options.Get("connectedAnchor").IsNil() ? Vector2.zero : Vec(options.Get("connectedAnchor"));
                var distance = PresentationResources.Optional(options, "distance", 1, 0.001f, 10000);
                var spring = PresentationResources.Optional(options, "spring", 1, 0, 1000);
                var damping = PresentationResources.Optional(options, "damping", 0.5f, 0, 1);
                AnchoredJoint2D j;
                switch (kind)
                {
                    case "fixed": j = record.Object.AddComponent<FixedJoint2D>(); break;
                    case "hinge": j = record.Object.AddComponent<HingeJoint2D>(); break;
                    case "distance": var d = record.Object.AddComponent<DistanceJoint2D>(); d.autoConfigureDistance = false; d.distance = distance; j = d; break;
                    case "spring": var s = record.Object.AddComponent<SpringJoint2D>(); s.autoConfigureDistance = false; s.distance = distance; s.frequency = spring; s.dampingRatio = damping; j = s; break;
                    default: throw new ArgumentException("Unsupported 2D joint.");
                }
                j.connectedBody = connected?.Object.GetComponent<Rigidbody2D>(); j.autoConfigureConnectedAnchor = false;
                j.anchor = anchor; j.connectedAnchor = other; j.breakForce = force; j.breakTorque = torque; j.enableCollision = collision; joint = j;
            }
            else
            {
                if (record.Object.GetComponent<Rigidbody>() == null || connected != null && connected.Object.GetComponent<Rigidbody>() == null) throw new InvalidOperationException("3D bodies required.");
                if (record.Object.GetComponents<UnityEngine.Joint>().Length >= 16) throw new InvalidOperationException("Joint capacity exceeded.");
                var anchor = options.Get("anchor").IsNil() ? Vector3.zero : Vector(options.Get("anchor"));
                var other = options.Get("connectedAnchor").IsNil() ? Vector3.zero : Vector(options.Get("connectedAnchor"));
                var axis = options.Get("axis").IsNil() ? Vector3.right : StageNineValues.Direction(options.Get("axis"));
                var distance = PresentationResources.Optional(options, "distance", 1, 0, 10000);
                var spring = PresentationResources.Optional(options, "spring", 1, 0, 100000);
                var damping = PresentationResources.Optional(options, "damping", 0.5f, 0, 100000);
                var linearMotion = options.Get("linearMotion").IsNil() ? ConfigurableJointMotion.Locked : EnumValue<ConfigurableJointMotion>(options.Get("linearMotion"));
                var angularMotion = options.Get("angularMotion").IsNil() ? ConfigurableJointMotion.Free : EnumValue<ConfigurableJointMotion>(options.Get("angularMotion"));
                UnityEngine.Joint j;
                switch (kind)
                {
                    case "fixed": j = record.Object.AddComponent<FixedJoint>(); break;
                    case "hinge": j = record.Object.AddComponent<HingeJoint>(); break;
                    case "spring": var s = record.Object.AddComponent<SpringJoint>(); s.minDistance = distance; s.maxDistance = distance; s.spring = spring; s.damper = damping; j = s; break;
                    case "configurable":
                        var c = record.Object.AddComponent<ConfigurableJoint>();
                        c.xMotion = c.yMotion = c.zMotion = linearMotion;
                        c.angularXMotion = c.angularYMotion = c.angularZMotion = angularMotion;
                        var limit = c.linearLimit; limit.limit = distance; c.linearLimit = limit;
                        j = c;
                        break;
                    default: throw new ArgumentException("Unsupported 3D joint.");
                }
                j.connectedBody = connected?.Object.GetComponent<Rigidbody>(); j.autoConfigureConnectedAnchor = false;
                j.anchor = anchor; j.connectedAnchor = other; j.axis = axis; j.breakForce = force; j.breakTorque = torque; j.enableCollision = collision; joint = j;
            }
            return ComponentHandle(record, joint, connected);
        }
        private DynValue ComponentHandle(EntityRecord owner, Component component, EntityRecord connected, UnityEngine.Object ownedAsset = null)
        {
            var t = new Table(script);
            var life = new ComponentLifetime(component, ownedAsset);
            life.Owner = owner.Scope.Track(life);
            if (connected != null) life.Connected = connected.Scope.TrackDependency(life);
            Bind(t, "isAlive", 1, 1, a => DynValue.NewBoolean(a[0].Type == DataType.Table && a[0].Table == t && owner.Alive && life.Alive));
            RegisterComponentControls(t, owner, component, connected, life);
            Bind(t, "remove", 1, 1, a =>
            {
                if (a[0].Type != DataType.Table || a[0].Table != t || !life.Alive) throw new InvalidOperationException("Invalid component handle.");
                ExecutionPolicy.RequireOwnership(owner.Scope); Writable(owner);
                if (connected != null) ExecutionPolicy.RequireOwnership(connected.Scope);
                if (materials.TryGetValue(component, out var material)) material.Dispose();
                life.Dispose(); return DynValue.Nil;
            });
            return DynValue.NewTable(t);
        }
        private sealed class ComponentLifetime : IDisposable
        {
            private Component component;
            private UnityEngine.Object ownedAsset;
            internal ComponentLifetime(Component component, UnityEngine.Object ownedAsset) { this.component = component; this.ownedAsset = ownedAsset; }
            internal bool Alive => component != null;
            internal ResourceScope.Registration Owner;
            internal ResourceScope.Registration Connected;
            public void Dispose()
            {
                Owner?.Dispose(); Connected?.Dispose();
                if (component is MeshCollider mesh && mesh != null && ownedAsset != null) mesh.sharedMesh = null;
                if (component != null) EntityService.DestroyObject(component);
                component = null;
                if (ownedAsset != null) EntityService.DestroyObject(ownedAsset);
                ownedAsset = null;
            }
        }
        private DynValue World(string dimension, ResourceScope owner)
        {
            worlds.RemoveWhere(scene => !scene.IsValid() || !scene.isLoaded);
            if (!Application.isPlaying || NetworkAuthority.SessionActive || worlds.Count >= 8) throw new InvalidOperationException("Local physics worlds require offline Play Mode (maximum eight).");
            var twoD = dimension == "2D";
            if (!twoD && dimension != "3D") throw new ArgumentException("Expected 2D or 3D.");
            var lifetime = owner.CreateChild("physics-world");
            Scene scene;
            try { scene = SceneManager.CreateScene("Horizen Physics " + Guid.NewGuid().ToString("N"), new CreateSceneParameters(twoD ? LocalPhysicsMode.Physics2D : LocalPhysicsMode.Physics3D)); }
            catch { lifetime.Dispose(); throw; }
            worlds.Add(scene);
            lifetime.Track(new WorldLifetime(() =>
            {
                if (scene.IsValid() && scene.isLoaded) SceneManager.UnloadSceneAsync(scene);
                else worlds.Remove(scene);
            }));
            var t = new Table(script);
            void Check() { if (lifetime.IsDisposed || !scene.IsValid() || !scene.isLoaded || NetworkAuthority.SessionActive) throw new InvalidOperationException("Physics world unavailable."); }
            Bind(t, "createEntity", 1, 1, a =>
            {
                Check(); var entity = entities.Create(String(a[0]), lifetime, true);
                try { SceneManager.MoveGameObjectToScene(entity.Object, scene); return entity.Handle; }
                catch { entities.RequestDestroy(entity); throw; }
            });
            Bind(t, "step", 1, 1, a =>
            {
                Check(); ExecutionPolicy.RequireOwnership(lifetime); var step = StageNineValues.Positive(a[0], 0.1f);
                if (twoD) scene.GetPhysicsScene2D().Simulate(step); else scene.GetPhysicsScene().Simulate(step);
                return DynValue.Nil;
            });
            Bind(t, "close", 0, 0, a => { lifetime.CloseFromScript(); return DynValue.Nil; });
            if (twoD) RegisterQueries(t, () => { Check(); return scene.GetPhysicsScene2D(); });
            else Bind(t, "raycastAll", 3, 4, a =>
            {
                Check(); var count = scene.GetPhysicsScene().Raycast(Vector(a[0]), StageNineValues.Direction(a[1]), hits3D, StageNineValues.Positive(a[2], 1000000), a.Count == 4 ? StageNineValues.Integer(a[3], int.MinValue, int.MaxValue) : UnityEngine.Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                if (count > Limit) throw new InvalidOperationException("Physics result limit exceeded.");
                var list = new Table(script); var index = 0;
                foreach (var hit in hits3D.Take(count).OrderBy(h => h.distance))
                {
                    var row = new Table(script); row.Set("entity", entities.Wrap(hit.collider.gameObject)); row.Set("point", Vector(script, hit.point)); row.Set("normal", Vector(script, hit.normal)); row.Set("distance", DynValue.NewNumber(hit.distance)); list.Set(++index, DynValue.NewTable(row));
                }
                return DynValue.NewTable(list);
            });
            return DynValue.NewTable(t);
        }
        private sealed class WorldLifetime : IDisposable
        {
            private Action close;
            internal WorldLifetime(Action close) { this.close = close; }
            public void Dispose() { var callback = close; close = null; callback?.Invoke(); }
        }
    }
}
