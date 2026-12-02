using System;
using System.Linq;
using Horizen.Entities;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using NativePhysics = UnityEngine.Physics;

namespace Horizen.Gameplay.Physics
{
    /// <summary>Exposes bounded native 3D physics queries and rigidbody controls.</summary>
    internal sealed class PhysicsBindings
    {
        private readonly Script script;
        private readonly EntityService entities;
        private const int Limit = 256;
        private readonly RaycastHit[] hitBuffer = new RaycastHit[Limit + 1];
        private readonly Collider[] colliderBuffer = new Collider[Limit + 1];
        internal PhysicsBindings(Script script, EntityService entities) { this.script = script; this.entities = entities; }

        internal void Register()
        {
            var module = new Table(script); script.Globals.Set("Physics", DynValue.NewTable(module));
            Bind(module, "raycast", 3, 5, a =>
            {
                return NativePhysics.Raycast(Vector(a[0]), StageNineValues.Direction(a[1]), out var hit, Distance(a[2]), Mask(a, 3), Trigger(a, 4)) ? Hit(hit) : DynValue.Nil;
            });
            Bind(module, "raycastAll", 3, 5, a => Hits(NativePhysics.RaycastNonAlloc(Vector(a[0]), StageNineValues.Direction(a[1]), hitBuffer, Distance(a[2]), Mask(a, 3), Trigger(a, 4))));
            Bind(module, "linecast", 2, 4, a => NativePhysics.Linecast(Vector(a[0]), Vector(a[1]), out var hit, Mask(a, 2), Trigger(a, 3)) ? Hit(hit) : DynValue.Nil);
            Bind(module, "sphereCast", 4, 6, a => NativePhysics.SphereCast(Vector(a[0]), Radius(a[1]), StageNineValues.Direction(a[2]), out var hit, Distance(a[3]), Mask(a, 4), Trigger(a, 5)) ? Hit(hit) : DynValue.Nil);
            Bind(module, "capsuleCast", 5, 7, a => NativePhysics.CapsuleCast(Vector(a[0]), Vector(a[1]), Radius(a[2]), StageNineValues.Direction(a[3]), out var hit, Distance(a[4]), Mask(a, 5), Trigger(a, 6)) ? Hit(hit) : DynValue.Nil);
            Bind(module, "boxCast", 5, 7, a => NativePhysics.BoxCast(Vector(a[0]), Extents(a[1]), StageNineValues.Direction(a[2]), out var hit, Rotation(a[3]), Distance(a[4]), Mask(a, 5), Trigger(a, 6)) ? Hit(hit) : DynValue.Nil);
            Bind(module, "overlapSphere", 2, 4, a => Colliders(NativePhysics.OverlapSphereNonAlloc(Vector(a[0]), Radius(a[1]), colliderBuffer, Mask(a, 2), Trigger(a, 3))));
            Bind(module, "overlapBox", 3, 5, a => Colliders(NativePhysics.OverlapBoxNonAlloc(Vector(a[0]), Extents(a[1]), colliderBuffer, Rotation(a[2]), Mask(a, 3), Trigger(a, 4))));
            Bind(module, "overlapCapsule", 3, 5, a => Colliders(NativePhysics.OverlapCapsuleNonAlloc(Vector(a[0]), Vector(a[1]), Radius(a[2]), colliderBuffer, Mask(a, 3), Trigger(a, 4))));
            Bind(module, "checkSphere", 2, 4, a => DynValue.NewBoolean(NativePhysics.CheckSphere(Vector(a[0]), Radius(a[1]), Mask(a, 2), Trigger(a, 3))));
            Bind(module, "checkBox", 3, 5, a => DynValue.NewBoolean(NativePhysics.CheckBox(Vector(a[0]), Extents(a[1]), Rotation(a[2]), Mask(a, 3), Trigger(a, 4))));
            Bind(module, "checkCapsule", 3, 5, a => DynValue.NewBoolean(NativePhysics.CheckCapsule(Vector(a[0]), Vector(a[1]), Radius(a[2]), Mask(a, 3), Trigger(a, 4))));
            Bind(module, "syncTransforms", 0, 0, a => Done(NativePhysics.SyncTransforms));
            Bind(module, "getGravity", 0, 0, a => Vector(script, NativePhysics.gravity));
            Bind(module, "getLayerMask", 1, 32, a => { var mask = 0; for (var i = 0; i < a.Count; i++) { var layer = LayerMask.NameToLayer(String(a[i])); if (layer < 0) throw new ArgumentException("Unknown Unity layer."); mask |= 1 << layer; } return DynValue.NewNumber(mask); });
            Bind(module, "getBody", 1, 1, a => Body(entities.Resolve(a[0])));
        }

        private static float Distance(DynValue value) => StageNineValues.Positive(value, 1000000);
        private static float Radius(DynValue value) => StageNineValues.Positive(value, 10000);
        private static Vector3 Extents(DynValue value) { var v = Vector(value); if (v.x <= 0 || v.y <= 0 || v.z <= 0 || v.sqrMagnitude > 100000000) throw new ArgumentException("Invalid half extents."); return v; }
        private static int Mask(CallbackArguments args, int i) => args.Count <= i || args[i].IsNil() ? NativePhysics.DefaultRaycastLayers : StageNineValues.Integer(args[i], int.MinValue, int.MaxValue);
        private static QueryTriggerInteraction Trigger(CallbackArguments args, int i)
        {
            if (args.Count <= i || args[i].IsNil()) return QueryTriggerInteraction.Ignore;
            if (!Enum.TryParse<QueryTriggerInteraction>(String(args[i]), true, out var value) || !Enum.IsDefined(typeof(QueryTriggerInteraction), value)) throw new ArgumentException("Unknown trigger mode.");
            return value;
        }
        private DynValue Hit(RaycastHit hit)
        {
            var table = new Table(script);
            table.Set("entity", hit.collider == null ? DynValue.Nil : entities.Wrap(hit.collider.gameObject));
            table.Set("body", hit.rigidbody == null ? DynValue.Nil : entities.Wrap(hit.rigidbody.gameObject));
            table.Set("point", Vector(script, hit.point)); table.Set("normal", Vector(script, hit.normal)); table.Set("distance", DynValue.NewNumber(hit.distance));
            return DynValue.NewTable(table);
        }
        private DynValue Hits(int count)
        {
            if (count > Limit) throw new InvalidOperationException("Physics result limit exceeded (256).");
            var list = new Table(script); var i = 0;
            foreach (var hit in hitBuffer.Take(count).OrderBy(h => h.distance).ThenBy(h => h.collider.GetEntityId())) list.Set(++i, Hit(hit));
            return DynValue.NewTable(list);
        }
        private DynValue Colliders(int count)
        {
            if (count > Limit) throw new InvalidOperationException("Physics result limit exceeded (256).");
            var list = new Table(script); var i = 0;
            foreach (var collider in colliderBuffer.Take(count).OrderBy(c => c.GetEntityId()))
            {
                var entry = new Table(script); entry.Set("entity", entities.Wrap(collider.gameObject));
                entry.Set("body", collider.attachedRigidbody == null ? DynValue.Nil : entities.Wrap(collider.attachedRigidbody.gameObject));
                entry.Set("isTrigger", DynValue.NewBoolean(collider.isTrigger)); list.Set(++i, DynValue.NewTable(entry));
            }
            return DynValue.NewTable(list);
        }
        private static DynValue Done(Action action) { action(); return DynValue.Nil; }

        private DynValue Body(EntityRecord record)
        {
            var body = record.Object.GetComponent<Rigidbody>();
            if (body == null) return DynValue.Nil;
            var table = new Table(script);
            void Method(string name, int min, int max, Func<CallbackArguments, DynValue> callback, bool mutation = false)
            {
                Bind(table, name, min + 1, max + 1, a =>
                {
                    if (a[0].Type != DataType.Table || a[0].Table != table || !record.Alive || body == null) throw new ScriptRuntimeException("Invalid rigidbody handle.");
                    if (mutation) Horizen.Networking.NetworkAuthority.RequireScriptMutation(record);
                    if (mutation && body.GetComponentInParent<UltimateCharacterLocomotion>(true) != null) throw new InvalidOperationException("Use native character locomotion controls for UCC rigidbodies.");
                    return callback(a);
                });
            }
            void Dynamic() { if (body.isKinematic) throw new InvalidOperationException("A dynamic rigidbody is required."); }
            void Kinematic() { if (!body.isKinematic) throw new InvalidOperationException("A kinematic rigidbody is required."); }
            Vector3 Bounded(DynValue value) { var v = Vector(value); if (v.sqrMagnitude > 10000000000f) throw new ArgumentException("Vector out of range."); return v; }
            ForceMode Mode(CallbackArguments args, int index)
            {
                if (args.Count <= index) return ForceMode.Force;
                if (!Enum.TryParse<ForceMode>(String(args[index]), true, out var mode) || !Enum.IsDefined(typeof(ForceMode), mode)) throw new ArgumentException("Unknown force mode.");
                return mode;
            }
            Method("getVelocity", 0, 0, a => Vector(script, body.linearVelocity));
            Method("getAngularVelocity", 0, 0, a => Vector(script, body.angularVelocity));
            Method("getPosition", 0, 0, a => Vector(script, body.position));
            Method("getRotation", 0, 0, a => Rotation(script, body.rotation));
            Method("getMass", 0, 0, a => DynValue.NewNumber(body.mass));
            Method("isKinematic", 0, 0, a => DynValue.NewBoolean(body.isKinematic));
            Method("isSleeping", 0, 0, a => DynValue.NewBoolean(body.IsSleeping()));
            Method("setMass", 1, 1, a => Done(() => body.mass = StageNineValues.Positive(a[1], 100000)), true);
            Method("setKinematic", 1, 1, a => Done(() => body.isKinematic = Boolean(a[1])), true);
            Method("setGravityEnabled", 1, 1, a => Done(() => body.useGravity = Boolean(a[1])), true);
            Method("setDamping", 2, 2, a => Done(() => { var linear = StageNineValues.Positive(a[1], 1000, true); var angular = StageNineValues.Positive(a[2], 1000, true); body.linearDamping = linear; body.angularDamping = angular; }), true);
            Method("setVelocity", 1, 1, a => Done(() => { Dynamic(); body.linearVelocity = Bounded(a[1]); }), true);
            Method("setAngularVelocity", 1, 1, a => Done(() => { Dynamic(); body.angularVelocity = Bounded(a[1]); }), true);
            Method("addForce", 1, 2, a => Done(() => { Dynamic(); body.AddForce(Bounded(a[1]), Mode(a, 2)); }), true);
            Method("addRelativeForce", 1, 2, a => Done(() => { Dynamic(); body.AddRelativeForce(Bounded(a[1]), Mode(a, 2)); }), true);
            Method("addTorque", 1, 2, a => Done(() => { Dynamic(); body.AddTorque(Bounded(a[1]), Mode(a, 2)); }), true);
            Method("addForceAtPosition", 2, 3, a => Done(() => { Dynamic(); body.AddForceAtPosition(Bounded(a[1]), Vector(a[2]), Mode(a, 3)); }), true);
            Method("movePosition", 1, 1, a => Done(() => { Kinematic(); body.MovePosition(Vector(a[1])); }), true);
            Method("moveRotation", 1, 1, a => Done(() => { Kinematic(); body.MoveRotation(Rotation(a[1])); }), true);
            Method("sleep", 0, 0, a => Done(body.Sleep), true);
            Method("wake", 0, 0, a => Done(body.WakeUp), true);
            Method("getPointVelocity", 1, 1, a => Vector(script, body.GetPointVelocity(Vector(a[1]))));
            return DynValue.NewTable(table);
        }
    }
}
