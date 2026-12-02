using System;
using System.Collections.Generic;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character;
using UnityEngine;

namespace Horizen.Entities
{
    /// <summary>Explicit native component allowlist and validated property access.</summary>
    internal static class NativeComponents
    {
        private static readonly Dictionary<string, Type> Types = new Dictionary<string, Type>(StringComparer.Ordinal)
        {
            ["boxCollider"] = typeof(BoxCollider), ["sphereCollider"] = typeof(SphereCollider),
            ["capsuleCollider"] = typeof(CapsuleCollider), ["rigidbody"] = typeof(Rigidbody),
            ["light"] = typeof(Light), ["camera"] = typeof(Camera), ["audioSource"] = typeof(AudioSource),
            ["particleSystem"] = typeof(ParticleSystem), ["animator"] = typeof(Animator), ["meshRenderer"] = typeof(MeshRenderer), ["meshFilter"] = typeof(MeshFilter)
        };

        internal static Type TypeFor(string name) => Types.TryGetValue(name, out var type) ? type : throw new ScriptRuntimeException($"Unsupported component '{name}'.");

        internal static DynValue Handle(Script script, EntityRecord entity, Component component, string type)
        {
            if (component == null) return DynValue.Nil;
            var id = component.GetEntityId();
            if (entity.ComponentHandles.TryGetValue(id, out var cached) && ReferenceEquals(cached.Component, component)) return cached.Handle;
            var table = new Table(script);
            table.Set("type", DynValue.NewString(type));
            var removed = false;
            void Check(CallbackArguments args)
            {
                if (args[0].Type != DataType.Table || args[0].Table != table) throw new ScriptRuntimeException("Expected this component handle.");
                if (removed || !entity.Alive || component == null) throw new ScriptRuntimeException("Component is no longer alive.");
            }
            LuaValues.Bind(table, "isAlive", 1, 1, args =>
            {
                if (args[0].Type != DataType.Table || args[0].Table != table) throw new ScriptRuntimeException("Expected this component handle.");
                return DynValue.NewBoolean(!removed && entity.Alive && component != null);
            });
            LuaValues.Bind(table, "getProperty", 2, 2, args => { Check(args); return Get(script, component, LuaValues.String(args[1])); });
            LuaValues.Bind(table, "setProperty", 3, 3, args => { Check(args); Horizen.Networking.NetworkAuthority.RequireScriptMutation(entity); CheckCharacterPhysics(component); Set(component, LuaValues.String(args[1]), args[2]); return DynValue.Nil; });
            LuaValues.Bind(table, "remove", 1, 1, args => { Check(args); Horizen.Networking.NetworkAuthority.RequireScriptMutation(entity); CheckCharacterPhysics(component); removed = true; EntityService.DestroyObject(component); return DynValue.Nil; });
            LuaValues.Bind(table, "setTrigger", 2, 2, args => { Check(args); Horizen.Networking.NetworkAuthority.RequireScriptMutation(entity); CheckCharacterPhysics(component); Set(component, "isTrigger", args[1]); return DynValue.Nil; });
            var handle = DynValue.NewTable(table);
            entity.ComponentHandles[id] = (component, handle);
            return handle;
        }

        private static void CheckCharacterPhysics(Component component)
        {
            Horizen.Networking.NetworkAuthority.RequireLocalHierarchy(component.gameObject);
            if ((component is Rigidbody || component is Collider) && component.GetComponentInParent<UltimateCharacterLocomotion>(true) != null)
                throw new ScriptRuntimeException("Use the native character physics API for UCC bodies and colliders.");
        }

        private static DynValue Get(Script script, Component component, string property)
        {
            if (property == "enabled")
            {
                if (component is Collider collider) return DynValue.NewBoolean(collider.enabled);
                if (component is Behaviour behavior) return DynValue.NewBoolean(behavior.enabled);
                if (component is Renderer renderer) return DynValue.NewBoolean(renderer.enabled);
            }
            if (component is Collider shape && property == "isTrigger") return DynValue.NewBoolean(shape.isTrigger);
            if (component is BoxCollider box)
            {
                if (property == "size") return LuaValues.Vector(script, box.size);
                if (property == "center") return LuaValues.Vector(script, box.center);
            }
            if (component is SphereCollider sphere)
            {
                if (property == "radius") return DynValue.NewNumber(sphere.radius);
                if (property == "center") return LuaValues.Vector(script, sphere.center);
            }
            if (component is CapsuleCollider capsule)
            {
                if (property == "radius") return DynValue.NewNumber(capsule.radius);
                if (property == "height") return DynValue.NewNumber(capsule.height);
                if (property == "center") return LuaValues.Vector(script, capsule.center);
                if (property == "direction") return DynValue.NewNumber(capsule.direction);
            }
            if (component is Rigidbody body)
            {
                switch (property)
                {
                    case "mass": return DynValue.NewNumber(body.mass);
                    case "useGravity": return DynValue.NewBoolean(body.useGravity);
                    case "isKinematic": return DynValue.NewBoolean(body.isKinematic);
                    case "velocity": return LuaValues.Vector(script, body.linearVelocity);
                    case "angularVelocity": return LuaValues.Vector(script, body.angularVelocity);
                }
            }
            if (component is Camera camera && property == "fieldOfView") return DynValue.NewNumber(camera.fieldOfView);
            if (component is Light light && property == "intensity") return DynValue.NewNumber(light.intensity);
            if (component is AudioSource audio && property == "volume") return DynValue.NewNumber(audio.volume);
            throw new ScriptRuntimeException($"Unsupported property '{property}' on {component.GetType().Name}.");
        }

        private static void Set(Component component, string property, DynValue value)
        {
            if (property == "enabled")
            {
                if (component is Collider collider) { collider.enabled = LuaValues.Boolean(value); return; }
                if (component is Behaviour behavior) { behavior.enabled = LuaValues.Boolean(value); return; }
                if (component is Renderer renderer) { renderer.enabled = LuaValues.Boolean(value); return; }
            }
            if (component is Collider shape && property == "isTrigger") { shape.isTrigger = LuaValues.Boolean(value); return; }
            if (component is BoxCollider box)
            {
                if (property == "size") { var size = LuaValues.Vector(value); if (size.x <= 0 || size.y <= 0 || size.z <= 0) throw new ScriptRuntimeException("Size must be positive."); box.size = size; return; }
                if (property == "center") { box.center = LuaValues.Vector(value); return; }
            }
            if (component is SphereCollider sphere)
            {
                if (property == "radius") { sphere.radius = Positive(value); return; }
                if (property == "center") { sphere.center = LuaValues.Vector(value); return; }
            }
            if (component is CapsuleCollider capsule)
            {
                if (property == "radius") { capsule.radius = Positive(value); return; }
                if (property == "height") { capsule.height = Positive(value); return; }
                if (property == "center") { capsule.center = LuaValues.Vector(value); return; }
                if (property == "direction") { var direction = LuaValues.Number(value); if (direction != 0 && direction != 1 && direction != 2) throw new ScriptRuntimeException("Direction must be 0, 1 or 2."); capsule.direction = (int)direction; return; }
            }
            if (component is Rigidbody body)
            {
                switch (property)
                {
                    case "mass": body.mass = Positive(value); return;
                    case "useGravity": body.useGravity = LuaValues.Boolean(value); return;
                    case "isKinematic": body.isKinematic = LuaValues.Boolean(value); return;
                    case "velocity": if (body.isKinematic) throw new ScriptRuntimeException("Cannot set velocity on a kinematic body."); body.linearVelocity = LuaValues.Vector(value); return;
                    case "angularVelocity": if (body.isKinematic) throw new ScriptRuntimeException("Cannot set velocity on a kinematic body."); body.angularVelocity = LuaValues.Vector(value); return;
                }
            }
            if (component is Camera camera && property == "fieldOfView") { camera.fieldOfView = Range(value, 1, 179); return; }
            if (component is Light light && property == "intensity") { light.intensity = Range(value, 0, float.MaxValue); return; }
            if (component is AudioSource audio && property == "volume") { audio.volume = Range(value, 0, 1); return; }
            throw new ScriptRuntimeException($"Unsupported property '{property}' on {component.GetType().Name}.");
        }

        private static float Positive(DynValue value)
        {
            var number = LuaValues.Number(value);
            if (number <= 0) throw new ScriptRuntimeException("Expected a positive value.");
            return number;
        }

        private static float Range(DynValue value, float min, float max)
        {
            var number = LuaValues.Number(value);
            if (number < min || number > max) throw new ScriptRuntimeException($"Expected a value between {min} and {max}.");
            return number;
        }
    }
}
