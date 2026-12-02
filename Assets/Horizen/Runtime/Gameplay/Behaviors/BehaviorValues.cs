using System;
using System.Collections.Generic;
using Horizen.Entities;
using Horizen.Gameplay.Behaviors.Tasks;
using Object = UnityEngine.Object;
using MoonSharp.Interpreter;
using Unity.Behavior;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay.Behaviors
{
    /// <summary>Converts the bounded Lua blackboard schema to native typed variables.</summary>
    internal sealed class BehaviorValues
    {
        private readonly Script script;
        private readonly EntityService entities;
        internal BehaviorValues(Script script, EntityService entities)
        {
            this.script = script;
            this.entities = entities;
        }

        internal static Type TypeFor(string name) => name switch
        {
            "boolean" => typeof(bool), "integer" => typeof(int), "number" => typeof(float),
            "string" => typeof(string), "vector3" => typeof(Vector3), "quaternion" => typeof(Quaternion),
            "entity" => typeof(GameObject), "transform" => typeof(Transform),
            "entityList" => typeof(List<GameObject>), "object" => typeof(Object), "objectList" => typeof(List<Object>), "transformList" => typeof(List<Transform>),
            "vector2" => typeof(Vector2), "vector4" => typeof(Vector4), "color" => typeof(Color), "rect" => typeof(Rect), _ => throw new ScriptRuntimeException("Unsupported blackboard type: " + name)
        };

        internal static int Integer(DynValue value, int min = int.MinValue, int max = int.MaxValue)
        {
            if (value.Type != DataType.Number || double.IsNaN(value.Number) || value.Number < min || value.Number > max || Math.Truncate(value.Number) != value.Number)
                throw new ScriptRuntimeException("Expected a bounded integer.");
            return (int)value.Number;
        }

        internal object Convert(Type type, DynValue value)
        {
            if (type == typeof(bool)) return Boolean(value);
            if (type == typeof(int)) return Integer(value);
            if (type == typeof(float)) return Number(value);
            if (type == typeof(string))
            {
                if (value.Type != DataType.String || value.String.Length > 4096) throw new ScriptRuntimeException("Expected a string of at most 4096 characters.");
                return value.String;
            }
            if (type == typeof(Vector2))
            {
                var t = Table(value); BehaviorCompiler.Keys(t, "x", "y"); return new Vector2(Number(t.Get("x")), Number(t.Get("y")));
            }
            if (type == typeof(Vector4))
            {
                var t = Table(value); BehaviorCompiler.Keys(t, "x", "y", "z", "w"); return new Vector4(Number(t.Get("x")), Number(t.Get("y")), Number(t.Get("z")), Number(t.Get("w")));
            }
            if (type == typeof(Color))
            {
                var t = Table(value); BehaviorCompiler.Keys(t, "r", "g", "b", "a"); return new Color(Number(t.Get("r")), Number(t.Get("g")), Number(t.Get("b")), Number(t.Get("a")));
            }
            if (type == typeof(Rect))
            {
                var t = Table(value); BehaviorCompiler.Keys(t, "x", "y", "width", "height"); return new Rect(Number(t.Get("x")), Number(t.Get("y")), Number(t.Get("width")), Number(t.Get("height")));
            }
            if (type == typeof(Vector3))
            {
                BehaviorCompiler.Keys(Table(value), "x", "y", "z");
                return Vector(value);
            }
            if (type == typeof(Quaternion))
            {
                BehaviorCompiler.Keys(Table(value), "x", "y", "z", "w");
                return Rotation(value);
            }
            if (type == typeof(Object))
            {
                if (value.IsNil()) return null;
                var table = Table(value);
                if (!table.Get("entity").IsNil() && !table.Get("component").IsNil())
                {
                    BehaviorCompiler.Keys(table, "entity", "component");
                    var entity = entities.Resolve(table.Get("entity"));
                    var component = BehaviorObjectTypes.Resolve(entity.Object, String(table.Get("component")));
                    return component != null ? component : throw new ScriptRuntimeException("Component reference is unavailable.");
                }
                return entities.Resolve(value).Object;
            }
            if (type == typeof(List<Object>))
            {
                var table = Table(value);
                if (table.MetaTable != null || table.Length > 128) throw new ScriptRuntimeException("Expected a bounded plain object list.");
                var count = 0;
                foreach (var pair in table.Pairs) count++;
                if (count != table.Length) throw new ScriptRuntimeException("Expected a contiguous object list.");
                var result = new List<Object>();
                for (var i = 1; i <= table.Length; i++) result.Add((Object)Convert(typeof(Object), table.Get(i)));
                return result;
            }
            if (type == typeof(GameObject)) return value.IsNil() ? null : entities.Resolve(value).Object;
            if (type == typeof(Transform)) return value.IsNil() ? null : entities.Resolve(value).Object.transform;
            if (type == typeof(List<GameObject>) || type == typeof(List<Transform>))
            {
                var table = Table(value);
                if (table.MetaTable != null || table.Length > 128) throw new ScriptRuntimeException("Expected a bounded plain entity list.");
                var objects = new List<GameObject>();
                var transforms = new List<Transform>();
                var count = 0;
                foreach (var pair in table.Pairs) count++;
                if (count != table.Length) throw new ScriptRuntimeException("Expected a contiguous entity list.");
                for (var i = 1; i <= table.Length; i++)
                {
                    var entity = entities.Resolve(table.Get(i)).Object;
                    if (type == typeof(List<GameObject>)) objects.Add(entity);
                    else transforms.Add(entity.transform);
                }
                return type == typeof(List<GameObject>) ? (object)objects : transforms;
            }
            throw new ScriptRuntimeException("Unsupported blackboard value type.");
        }

        internal BlackboardVariable Variable(Type type, DynValue value)
        {
            var native = Convert(type, value);
            if (type == typeof(bool)) return new BlackboardVariable<bool>((bool)native);
            if (type == typeof(int)) return new BlackboardVariable<int>((int)native);
            if (type == typeof(float)) return new BlackboardVariable<float>((float)native);
            if (type == typeof(string)) return new BlackboardVariable<string>((string)native);
            if (type == typeof(Vector2)) return new BlackboardVariable<Vector2>((Vector2)native);
            if (type == typeof(Vector4)) return new BlackboardVariable<Vector4>((Vector4)native);
            if (type == typeof(Color)) return new BlackboardVariable<Color>((Color)native);
            if (type == typeof(Rect)) return new BlackboardVariable<Rect>((Rect)native);
            if (type == typeof(Vector3)) return new BlackboardVariable<Vector3>((Vector3)native);
            if (type == typeof(Quaternion)) return new BlackboardVariable<Quaternion>((Quaternion)native);
            if (type == typeof(Object)) return new BlackboardVariable<Object>((Object)native);
            if (type == typeof(List<Object>)) return new BlackboardVariable<List<Object>>((List<Object>)native);
            if (type == typeof(GameObject)) return new BlackboardVariable<GameObject>((GameObject)native);
            if (type == typeof(Transform)) return new BlackboardVariable<Transform>((Transform)native);
            if (type == typeof(List<GameObject>)) return new BlackboardVariable<List<GameObject>>((List<GameObject>)native);
            if (type == typeof(List<Transform>)) return new BlackboardVariable<List<Transform>>((List<Transform>)native);
            throw new ScriptRuntimeException("Unsupported blackboard variable type.");
        }

        internal DynValue Lua(object value, Type declared = null)
        {
            if (value == null || value is Object nativeObject && nativeObject == null) return DynValue.Nil;
            if (value is bool boolean) return DynValue.NewBoolean(boolean);
            if (value is int integer) return DynValue.NewNumber(integer);
            if (value is float number) return DynValue.NewNumber(number);
            if (value is string text) return DynValue.NewString(text);
            if (value is Vector2 v2) return Fields(("x",v2.x),("y",v2.y));
            if (value is Vector4 v4) return Fields(("x",v4.x),("y",v4.y),("z",v4.z),("w",v4.w));
            if (value is Color c) return Fields(("r",c.r),("g",c.g),("b",c.b),("a",c.a));
            if (value is Rect rect) return Fields(("x",rect.x),("y",rect.y),("width",rect.width),("height",rect.height));
            if (value is Vector3 vector) return Vector(script, vector);
            if (value is Quaternion rotation) return Rotation(script, rotation);
            if (value is GameObject entity) return entity == null ? DynValue.Nil : entities.Wrap(entity);
            if (value is Transform transform && declared != typeof(Object)) return transform == null ? DynValue.Nil : entities.Wrap(transform.gameObject);
            if (value is Component component)
            {
                var name = BehaviorObjectTypes.Name(component);
                var componentEntity = entities.Wrap(component.gameObject);
                if (name == null || componentEntity.IsNil() || BehaviorObjectTypes.Resolve(component.gameObject, name) != component) return DynValue.Nil;
                var reference = new Table(script);
                reference.Set("entity", componentEntity);
                reference.Set("component", DynValue.NewString(name));
                return DynValue.NewTable(reference);
            }
            if (value is List<Object> references)
            {
                var result = new Table(script);
                var index = 0;
                foreach (var item in references)
                {
                    var reference = Lua(item, typeof(Object));
                    if (!reference.IsNil()) result.Set(++index, reference);
                }
                return DynValue.NewTable(result);
            }
            if (value is Object) return DynValue.Nil;
            if (value is List<GameObject> objects)
            {
                var result = new Table(script);
                var index = 0;
                foreach (var item in objects)
                    if (item != null) { var handle = entities.Wrap(item); if (!handle.IsNil()) result.Set(++index, handle); }
                return DynValue.NewTable(result);
            }
            if (value is List<Transform> transforms)
            {
                var result = new Table(script);
                var index = 0;
                foreach (var item in transforms)
                    if (item != null) { var handle = entities.Wrap(item.gameObject); if (!handle.IsNil()) result.Set(++index, handle); }
                return DynValue.NewTable(result);
            }
            throw new ScriptRuntimeException("Unsupported native blackboard value.");
        }

        private DynValue Fields(params (string Name, float Value)[] values)
        {
            var result = new Table(script);
            foreach (var value in values) result.Set(value.Name, DynValue.NewNumber(value.Value));
            return DynValue.NewTable(result);
        }

        internal static string Name(Type type)
        {
            if (type == typeof(bool)) return "boolean";
            if (type == typeof(int)) return "integer";
            if (type == typeof(float)) return "number";
            if (type == typeof(string)) return "string";
            if (type == typeof(Vector2)) return "vector2";
            if (type == typeof(Vector4)) return "vector4";
            if (type == typeof(Color)) return "color";
            if (type == typeof(Rect)) return "rect";
            if (type == typeof(Vector3)) return "vector3";
            if (type == typeof(Quaternion)) return "quaternion";
            if (type == typeof(Object)) return "object";
            if (type == typeof(List<Object>)) return "objectList";
            if (type == typeof(GameObject)) return "entity";
            if (type == typeof(Transform)) return "transform";
            if (type == typeof(List<GameObject>)) return "entityList";
            if (type == typeof(List<Transform>)) return "transformList";
            return null;
        }
    }
}
