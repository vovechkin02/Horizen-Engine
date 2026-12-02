using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Status = Unity.Behavior.Node.Status;

namespace Horizen.Gameplay.Behaviors.Tasks
{
    internal static partial class CoreTaskCatalog
    {
        private static void RegisterValues()
        {
            Compare<bool>("Unity/Math/BoolComparison");
            Add("Unity/Math/SetBool", typeof(bool), n => n.Store(n.Arg<bool>(0)), ("value", typeof(bool)));
            Compare<int>("Unity/Math/IntComparison");
            Add("Unity/Math/SetInt", typeof(int), n => n.Store(n.Arg<int>(0)), ("value", typeof(int)));
            Compare<float>("Unity/Math/FloatComparison");
            Add("Unity/Math/SetFloat", typeof(float), n => n.Store(n.Arg<float>(0)), ("value", typeof(float)));
            Add("Unity/Math/FloatAbs", typeof(float), n => n.Store(Math.Abs(n.Arg<float>(0))), ("value", typeof(float)));
            Add("Unity/Math/FloatClamp", typeof(float), n => n.Store(Mathf.Clamp(n.Arg<float>(0), n.Arg<float>(1), n.Arg<float>(2))), ("value", typeof(float)), ("min", typeof(float)), ("max", typeof(float)));
            Add("Unity/Math/IsFloatPositive", null, n => Test(n.Arg<float>(0) > 0), ("value", typeof(float)));
            Add("Unity/Math/FloatOperator", typeof(float), n => n.Store(FloatOperation(n.Arg<float>(0), n.Arg<float>(1), n.Arg<string>(2))), ("a", typeof(float)), ("b", typeof(float)), ("operator", typeof(string)));
            Add("Unity/Math/IntAbs", typeof(int), n => n.Store(Math.Abs(n.Arg<int>(0))), ("value", typeof(int)));
            Add("Unity/Math/IntClamp", typeof(int), n => n.Store(Mathf.Clamp(n.Arg<int>(0), n.Arg<int>(1), n.Arg<int>(2))), ("value", typeof(int)), ("min", typeof(int)), ("max", typeof(int)));
            Add("Unity/Math/IsIntPositive", null, n => Test(n.Arg<int>(0) > 0), ("value", typeof(int)));
            Add("Unity/Math/IntOperator", typeof(int), n => n.Store(IntOperation(n.Arg<int>(0), n.Arg<int>(1), n.Arg<string>(2))), ("a", typeof(int)), ("b", typeof(int)), ("operator", typeof(string)));
            Add("Unity/Math/BoolFlip", typeof(bool), n => n.Store(!n.Arg<bool>(0)), ("value", typeof(bool)));
            Add("Unity/Math/BoolOperator", typeof(bool), n => n.Store(BoolOperation(n.Arg<bool>(0), n.Arg<bool>(1), n.Arg<string>(2))), ("a", typeof(bool)), ("b", typeof(bool)), ("operator", typeof(string)));
            Add("Unity/Math/RandomBool", typeof(bool), n => n.Store(UnityEngine.Random.value < 0.5f));
            Add("Unity/Math/RandomFloat", typeof(float), n => n.Store(UnityEngine.Random.Range(n.Arg<float>(0), n.Arg<float>(1))), ("min", typeof(float)), ("max", typeof(float)));
            Add("Unity/Math/RandomInt", typeof(int), n => n.Store(RandomInteger(n.Arg<int>(0), n.Arg<int>(1), n.Arg<bool>(2))), ("min", typeof(int)), ("max", typeof(int)), ("inclusive", typeof(bool)));
            Add("Unity/Math/Lerp", typeof(float), n => n.Store(Mathf.Lerp(n.Arg<float>(0), n.Arg<float>(1), n.Arg<float>(2))), ("a", typeof(float)), ("b", typeof(float)), ("t", typeof(float)));
            Add("Unity/Math/LerpAngle", typeof(float), n => n.Store(Mathf.LerpAngle(n.Arg<float>(0), n.Arg<float>(1), n.Arg<float>(2))), ("a", typeof(float)), ("b", typeof(float)), ("t", typeof(float)));
            Add("Unity/Vector2/Distance", typeof(float), n => n.Store(Vector2.Distance(n.Arg<Vector2>(0), n.Arg<Vector2>(1))), ("a", typeof(Vector2)), ("b", typeof(Vector2)));
            Add("Unity/Vector2/Dot", typeof(float), n => n.Store(Vector2.Dot(n.Arg<Vector2>(0), n.Arg<Vector2>(1))), ("a", typeof(Vector2)), ("b", typeof(Vector2)));
            Add("Unity/Vector2/GetMagnitude", typeof(float), n => n.Store(n.Arg<Vector2>(0).magnitude), ("value", typeof(Vector2)));
            Add("Unity/Vector2/GetSqrMagnitude", typeof(float), n => n.Store(n.Arg<Vector2>(0).sqrMagnitude), ("value", typeof(Vector2)));
            Add("Unity/Vector2/Normalize", typeof(Vector2), n => n.Store(n.Arg<Vector2>(0).normalized), ("value", typeof(Vector2)));
            Add("Unity/Vector2/GetRightVector", typeof(Vector2), n => n.Store(Vector2.right));
            Add("Unity/Vector2/GetUpVector", typeof(Vector2), n => n.Store(Vector2.up));
            Add("Unity/Vector2/ClampMagnitude", typeof(Vector2), n => n.Store(Vector2.ClampMagnitude(n.Arg<Vector2>(0), n.Arg<float>(1))), ("a", typeof(Vector2)), ("value", typeof(float)));
            Add("Unity/Vector2/Lerp", typeof(Vector2), n => n.Store(Vector2.Lerp(n.Arg<Vector2>(0), n.Arg<Vector2>(1), n.Arg<float>(2))), ("a", typeof(Vector2)), ("b", typeof(Vector2)), ("value", typeof(float)));
            Add("Unity/Vector2/MoveTowards", typeof(Vector2), n => n.Store(Vector2.MoveTowards(n.Arg<Vector2>(0), n.Arg<Vector2>(1), n.Arg<float>(2))), ("a", typeof(Vector2)), ("b", typeof(Vector2)), ("value", typeof(float)));
            Add("Unity/Vector2/Multiply", typeof(Vector2), n => n.Store(n.Arg<Vector2>(0) * n.Arg<float>(1)), ("value", typeof(Vector2)), ("scalar", typeof(float)));
            Add("Unity/Vector2/Operator", typeof(Vector2), n => n.Store(VectorOperation(n.Arg<Vector2>(0), n.Arg<Vector2>(1), n.Arg<string>(2))), ("a", typeof(Vector2)), ("b", typeof(Vector2)), ("operator", typeof(string)));
            Add("Unity/Vector2/SetValue", typeof(Vector2), n => n.Store(n.Arg<Vector2>(0)), ("value", typeof(Vector2)));
            Add("Unity/Vector3/Distance", typeof(float), n => n.Store(Vector3.Distance(n.Arg<Vector3>(0), n.Arg<Vector3>(1))), ("a", typeof(Vector3)), ("b", typeof(Vector3)));
            Add("Unity/Vector3/Dot", typeof(float), n => n.Store(Vector3.Dot(n.Arg<Vector3>(0), n.Arg<Vector3>(1))), ("a", typeof(Vector3)), ("b", typeof(Vector3)));
            Add("Unity/Vector3/Angle", typeof(float), n => n.Store(Vector3.Angle(n.Arg<Vector3>(0), n.Arg<Vector3>(1))), ("a", typeof(Vector3)), ("b", typeof(Vector3)));
            Add("Unity/Vector3/GetMagnitude", typeof(float), n => n.Store(n.Arg<Vector3>(0).magnitude), ("value", typeof(Vector3)));
            Add("Unity/Vector3/GetSqrMagnitude", typeof(float), n => n.Store(n.Arg<Vector3>(0).sqrMagnitude), ("value", typeof(Vector3)));
            Add("Unity/Vector3/Normalize", typeof(Vector3), n => n.Store(n.Arg<Vector3>(0).normalized), ("value", typeof(Vector3)));
            Add("Unity/Vector3/GetRightVector", typeof(Vector3), n => n.Store(Vector3.right));
            Add("Unity/Vector3/GetUpVector", typeof(Vector3), n => n.Store(Vector3.up));
            Add("Unity/Vector3/GetForwardVector", typeof(Vector3), n => n.Store(Vector3.forward));
            Add("Unity/Vector3/ClampMagnitude", typeof(Vector3), n => n.Store(Vector3.ClampMagnitude(n.Arg<Vector3>(0), n.Arg<float>(1))), ("a", typeof(Vector3)), ("value", typeof(float)));
            Add("Unity/Vector3/Lerp", typeof(Vector3), n => n.Store(Vector3.Lerp(n.Arg<Vector3>(0), n.Arg<Vector3>(1), n.Arg<float>(2))), ("a", typeof(Vector3)), ("b", typeof(Vector3)), ("value", typeof(float)));
            Add("Unity/Vector3/MoveTowards", typeof(Vector3), n => n.Store(Vector3.MoveTowards(n.Arg<Vector3>(0), n.Arg<Vector3>(1), n.Arg<float>(2))), ("a", typeof(Vector3)), ("b", typeof(Vector3)), ("value", typeof(float)));
            Add("Unity/Vector3/Multiply", typeof(Vector3), n => n.Store(n.Arg<Vector3>(0) * n.Arg<float>(1)), ("value", typeof(Vector3)), ("scalar", typeof(float)));
            Add("Unity/Vector3/Operator", typeof(Vector3), n => n.Store(VectorOperation(n.Arg<Vector3>(0), n.Arg<Vector3>(1), n.Arg<string>(2))), ("a", typeof(Vector3)), ("b", typeof(Vector3)), ("operator", typeof(string)));
            Add("Unity/Vector3/SetValue", typeof(Vector3), n => n.Store(n.Arg<Vector3>(0)), ("value", typeof(Vector3)));
            Add("Unity/Vector2/GetVector3", typeof(Vector3), n => n.Store((Vector3)n.Arg<Vector2>(0)), ("value", typeof(Vector2)));
            Add("Unity/Vector3/GetVector2", typeof(Vector2), n => n.Store((Vector2)n.Arg<Vector3>(0)), ("value", typeof(Vector3)));
            Add("Unity/Vector2/SetXY", typeof(Vector2), n => n.Store(new Vector2(n.Arg<float>(0), n.Arg<float>(1))), ("x", typeof(float)), ("y", typeof(float)));
            Add("Unity/Vector3/SetXYZ", typeof(Vector3), n => n.Store(new Vector3(n.Arg<float>(0), n.Arg<float>(1), n.Arg<float>(2))), ("x", typeof(float)), ("y", typeof(float)), ("z", typeof(float)));
            Add("Unity/Vector3/RotateTowards", typeof(Vector3), n => n.Store(Vector3.RotateTowards(n.Arg<Vector3>(0), n.Arg<Vector3>(1), n.Arg<float>(2), n.Arg<float>(3))), ("a", typeof(Vector3)), ("b", typeof(Vector3)), ("radians", typeof(float)), ("magnitude", typeof(float)));
            Add("Unity/Quaternion/Angle", typeof(float), n => n.Store(Quaternion.Angle(n.Arg<Quaternion>(0), n.Arg<Quaternion>(1))), ("a", typeof(Quaternion)), ("b", typeof(Quaternion)));
            Add("Unity/Quaternion/Dot", typeof(float), n => n.Store(Quaternion.Dot(n.Arg<Quaternion>(0), n.Arg<Quaternion>(1))), ("a", typeof(Quaternion)), ("b", typeof(Quaternion)));
            Add("Unity/Quaternion/Lerp", typeof(Quaternion), n => n.Store(Quaternion.Lerp(n.Arg<Quaternion>(0), n.Arg<Quaternion>(1), n.Arg<float>(2))), ("a", typeof(Quaternion)), ("b", typeof(Quaternion)), ("value", typeof(float)));
            Add("Unity/Quaternion/Slerp", typeof(Quaternion), n => n.Store(Quaternion.Slerp(n.Arg<Quaternion>(0), n.Arg<Quaternion>(1), n.Arg<float>(2))), ("a", typeof(Quaternion)), ("b", typeof(Quaternion)), ("value", typeof(float)));
            Add("Unity/Quaternion/RotateTowards", typeof(Quaternion), n => n.Store(Quaternion.RotateTowards(n.Arg<Quaternion>(0), n.Arg<Quaternion>(1), n.Arg<float>(2))), ("a", typeof(Quaternion)), ("b", typeof(Quaternion)), ("value", typeof(float)));
            Add("Unity/Quaternion/Identity", typeof(Quaternion), n => n.Store(Quaternion.identity));
            Add("Unity/Quaternion/Inverse", typeof(Quaternion), n => n.Store(Quaternion.Inverse(n.Arg<Quaternion>(0))), ("value", typeof(Quaternion)));
            Add("Unity/Quaternion/Euler", typeof(Quaternion), n => n.Store(Quaternion.Euler(n.Arg<Vector3>(0))), ("value", typeof(Vector3)));
            Add("Unity/Quaternion/AngleAxis", typeof(Quaternion), n => n.Store(Quaternion.AngleAxis(n.Arg<float>(0), n.Arg<Vector3>(1))), ("angle", typeof(float)), ("axis", typeof(Vector3)));
            Add("Unity/Quaternion/FromToRotation", typeof(Quaternion), n => n.Store(Quaternion.FromToRotation(n.Arg<Vector3>(0), n.Arg<Vector3>(1))), ("a", typeof(Vector3)), ("b", typeof(Vector3)));
            Add("Unity/Quaternion/LookRotation", typeof(Quaternion), n => n.Store(Quaternion.LookRotation(n.Arg<Vector3>(0), n.Arg<Vector3>(1))), ("forward", typeof(Vector3)), ("up", typeof(Vector3)));
            Compare<bool>("Unity/SharedVariables/CompareSharedBool");
            Add("Unity/SharedVariables/SetSharedBool", typeof(bool), n => n.Store(n.Arg<bool>(0)), ("value", typeof(bool)));
            Compare<float>("Unity/SharedVariables/CompareSharedFloat");
            Add("Unity/SharedVariables/SetSharedFloat", typeof(float), n => n.Store(n.Arg<float>(0)), ("value", typeof(float)));
            Compare<int>("Unity/SharedVariables/CompareSharedInt");
            Add("Unity/SharedVariables/SetSharedInt", typeof(int), n => n.Store(n.Arg<int>(0)), ("value", typeof(int)));
            Compare<string>("Unity/SharedVariables/CompareSharedString");
            Add("Unity/SharedVariables/SetSharedString", typeof(string), n => n.Store(n.Arg<string>(0)), ("value", typeof(string)));
            Compare<GameObject>("Unity/SharedVariables/CompareSharedGameObject");
            Add("Unity/SharedVariables/SetSharedGameObject", typeof(GameObject), n => n.Store(n.Arg<GameObject>(0)), ("value", typeof(GameObject)));
            Compare<Quaternion>("Unity/SharedVariables/CompareSharedQuaternion");
            Add("Unity/SharedVariables/SetSharedQuaternion", typeof(Quaternion), n => n.Store(n.Arg<Quaternion>(0)), ("value", typeof(Quaternion)));
            Compare<Vector2>("Unity/SharedVariables/CompareSharedVector2");
            Add("Unity/SharedVariables/SetSharedVector2", typeof(Vector2), n => n.Store(n.Arg<Vector2>(0)), ("value", typeof(Vector2)));
            Compare<Vector3>("Unity/SharedVariables/CompareSharedVector3");
            Add("Unity/SharedVariables/SetSharedVector3", typeof(Vector3), n => n.Store(n.Arg<Vector3>(0)), ("value", typeof(Vector3)));
            Compare<Vector4>("Unity/SharedVariables/CompareSharedVector4");
            Add("Unity/SharedVariables/SetSharedVector4", typeof(Vector4), n => n.Store(n.Arg<Vector4>(0)), ("value", typeof(Vector4)));
            Compare<Color>("Unity/SharedVariables/CompareSharedColor");
            Add("Unity/SharedVariables/SetSharedColor", typeof(Color), n => n.Store(n.Arg<Color>(0)), ("value", typeof(Color)));
            Compare<Rect>("Unity/SharedVariables/CompareSharedRect");
            Add("Unity/SharedVariables/SetSharedRect", typeof(Rect), n => n.Store(n.Arg<Rect>(0)), ("value", typeof(Rect)));
            Add("Unity/String/SetString", typeof(string), n => n.Store(n.Arg<string>(0)), ("value", typeof(string)));
            Add("Unity/String/BuildString", typeof(string), n => n.Store(n.Arg<string>(0) + n.Arg<string>(1)), ("a", typeof(string)), ("b", typeof(string)));
            Add("Unity/String/GetLength", typeof(int), n => n.Store(n.Arg<string>(0).Length), ("value", typeof(string)));
            Add("Unity/String/IsNullOrEmpty", null, n => Test(string.IsNullOrEmpty(n.Arg<string>(0))), ("value", typeof(string)));
            Add("Unity/String/GetSubstring", typeof(string), n => n.Store(n.Arg<string>(0).Substring(n.Arg<int>(1), n.Arg<int>(2))), ("value", typeof(string)), ("start", typeof(int)), ("length", typeof(int)));
            Add("Unity/String/Replace", typeof(string), n => n.Store(n.Arg<string>(0).Replace(n.Arg<string>(1), n.Arg<string>(2))), ("value", typeof(string)), ("old", typeof(string)), ("new", typeof(string)));
            Add("Unity/String/CompareTo", typeof(int), n => n.Store(string.CompareOrdinal(n.Arg<string>(0), n.Arg<string>(1))), ("a", typeof(string)), ("b", typeof(string)));
            Add("Unity/String/Format", typeof(string), n => n.Store(string.Format(System.Globalization.CultureInfo.InvariantCulture, n.Arg<string>(0), n.Arg<string>(1))), ("format", typeof(string)), ("value", typeof(string)));
            Add("Unity/Time/GetDeltaTime", typeof(float), n => n.Store(Time.deltaTime));
            Add("Unity/Time/GetRealtimeSinceStartup", typeof(float), n => n.Store(Time.realtimeSinceStartup));
            Add("Unity/Time/GetTime", typeof(float), n => n.Store(Time.time));
            Add("Unity/Time/GetTimeScale", typeof(float), n => n.Store(Time.timeScale));
        }
        private static int RandomInteger(int minimum, int maximum, bool inclusive)
        {
            if (maximum < minimum || (!inclusive && minimum == maximum)) throw new ArgumentException("Invalid random range.");
            if (!inclusive) return UnityEngine.Random.Range(minimum, maximum);
            // Use a double for the full signed integer range, avoiding maximum + 1 overflow.
            var sample = UnityEngine.Random.value;
            var offset = Math.Min((long)maximum - minimum, (long)(sample * ((double)maximum - minimum + 1)));
            return (int)(minimum + offset);
        }

        private static float FloatOperation(float a, float b, string op) => op switch
        { "add" => a+b, "subtract" => a-b, "multiply" => a*b, "divide" when b != 0 => a/b, "modulo" when b != 0 => a%b, _ => throw new ArgumentException("Invalid arithmetic operation.") };
        private static int IntOperation(int a, int b, string op) => op switch
        { "add" => checked(a+b), "subtract" => checked(a-b), "multiply" => checked(a*b), "divide" when b != 0 => a/b, "modulo" when b != 0 => a%b, _ => throw new ArgumentException("Invalid arithmetic operation.") };
        private static bool BoolOperation(bool a, bool b, string op) => op switch
        { "and" => a && b, "or" => a || b, "xor" => a ^ b, _ => throw new ArgumentException("Invalid boolean operation.") };
        private static Vector2 VectorOperation(Vector2 a, Vector2 b, string op) => op switch
        { "add" => a+b, "subtract" => a-b, "multiply" => Vector2.Scale(a,b), "divide" when b.x != 0 && b.y != 0 => new Vector2(a.x/b.x,a.y/b.y), _ => throw new ArgumentException("Invalid vector operation.") };
        private static Vector3 VectorOperation(Vector3 a, Vector3 b, string op) => op switch
        { "add" => a+b, "subtract" => a-b, "multiply" => Vector3.Scale(a,b), "divide" when b.x != 0 && b.y != 0 && b.z != 0 => new Vector3(a.x/b.x,a.y/b.y,a.z/b.z), _ => throw new ArgumentException("Invalid vector operation.") };
    }
}
