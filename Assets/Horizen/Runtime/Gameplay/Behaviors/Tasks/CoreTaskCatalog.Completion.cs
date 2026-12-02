using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Status = Unity.Behavior.Node.Status;
using Object = UnityEngine.Object;

namespace Horizen.Gameplay.Behaviors.Tasks
{
    internal static partial class CoreTaskCatalog
    {
        private sealed class Member
        {
            internal Type Type;
            internal Func<GameObject, object> Read;
            internal Action<GameObject, object> Write;
        }
        private static readonly Dictionary<string, Member> Members = new Dictionary<string, Member>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Action<GameObject>> Methods = new Dictionary<string, Action<GameObject>>(StringComparer.Ordinal);
        internal static IEnumerable<string> MemberNames => Members.Keys;
        internal static IEnumerable<string> MethodNames => Methods.Keys;
        internal static bool MemberWritable(string name) => Members.TryGetValue(name, out var member) && member.Write != null;
        internal static Type MemberType(string name) => Members.TryGetValue(name, out var member) ? member.Type : null;

        private static void RegisterCompletion()
        {
            Add("Actions/StartBehaviorTree", null, n => n.Relay.TreeCommand(n, "start"), ("target", typeof(GameObject)), ("waitForCompletion", typeof(bool)), ("synchronizeVariables", typeof(bool)));
            Add("Actions/StopBehaviorTree", null, n => n.Relay.TreeCommand(n, "stop"), ("target", typeof(GameObject)));
            Add("Actions/RestartBehaviorTree", null, n => n.Relay.TreeCommand(n, "restart"), ("target", typeof(GameObject)));
            Add("Actions/PerformInterruption", null, n => Test(n.Target().GetComponent<BehaviorSignalRelay>()?.Interrupt(n.Arg<string>(1), n.Arg<bool>(2)) == true), ("target", typeof(GameObject)), ("key", typeof(string)), ("success", typeof(bool)));

            // Field adapters operate on the explicit state of a uniquely attached Lua component.
            // The object sentinel in these descriptors means a compile-time valueType, never CLR userdata.
            Add("Actions/Reflection/GetFieldValue", typeof(object), n => n.Services.Field(n, "get"), ("target", typeof(GameObject)), ("module", typeof(string)), ("field", typeof(string)));
            Add("Actions/Reflection/SetFieldValue", null, n => n.Services.Field(n, "set"), ("target", typeof(GameObject)), ("module", typeof(string)), ("field", typeof(string)), ("value", typeof(object)));
            Add("Conditionals/Reflection/CompareFieldValue", null, n => n.Services.Field(n, "compare"), ("target", typeof(GameObject)), ("module", typeof(string)), ("field", typeof(string)), ("value", typeof(object)), ("operator", typeof(string)));
            Add("Actions/Reflection/GetPropertyValue", typeof(object), n => PropertyAccess(n, "get"), ("target", typeof(GameObject)), ("member", typeof(string)));
            Add("Actions/Reflection/SetPropertyValue", null, n => PropertyAccess(n, "set"), ("target", typeof(GameObject)), ("member", typeof(string)), ("value", typeof(object)));
            Add("Conditionals/Reflection/ComparePropertyValue", null, n => PropertyAccess(n, "compare"), ("target", typeof(GameObject)), ("member", typeof(string)), ("value", typeof(object)), ("operator", typeof(string)));
            Add("Actions/Reflection/InvokeMethod", null, n => Done(() => Methods[n.Arg<string>(1)](n.Target(true))), ("target", typeof(GameObject)), ("member", typeof(string)));
            MemberProperty("GameObject.name", g => g.name, (g, v) => { if (string.IsNullOrWhiteSpace(v) || v.Length > 512) throw new ArgumentException("Invalid object name."); g.name = v; });
            MemberProperty("GameObject.activeSelf", g => g.activeSelf);
            MemberProperty("Transform.position", g => g.transform.position, (g, v) => g.transform.position = v);
            MemberProperty("Transform.localPosition", g => g.transform.localPosition, (g, v) => g.transform.localPosition = v);
            MemberProperty("Transform.rotation", g => g.transform.rotation, (g, v) => g.transform.rotation = v);
            MemberProperty("Transform.localScale", g => g.transform.localScale, (g, v) => g.transform.localScale = v);
            MemberProperty("Light.intensity", g => Required<Light>(g).intensity, (g, v) => Required<Light>(g).intensity = v);
            MemberProperty("Light.color", g => Required<Light>(g).color, (g, v) => Required<Light>(g).color = v);
            MemberProperty("AudioSource.volume", g => Required<AudioSource>(g).volume, (g, v) => Required<AudioSource>(g).volume = v);
            MemberProperty("AudioSource.pitch", g => Required<AudioSource>(g).pitch, (g, v) => Required<AudioSource>(g).pitch = v);
            MemberProperty("AudioSource.isPlaying", g => Required<AudioSource>(g).isPlaying);
            MemberProperty("Animator.speed", g => Required<Animator>(g).speed, (g, v) => Required<Animator>(g).speed = v);
            MemberProperty("Rigidbody.mass", g => Required<Rigidbody>(g).mass, (g, v) => { if (v <= 0) throw new ArgumentException("Mass must be positive."); Required<Rigidbody>(g).mass = v; });
            MemberProperty("Rigidbody.useGravity", g => Required<Rigidbody>(g).useGravity, (g, v) => Required<Rigidbody>(g).useGravity = v);
            MemberProperty("BoxCollider.size", g => Required<BoxCollider>(g).size, (g, v) => Required<BoxCollider>(g).size = v);
            MemberProperty("Collider.enabled", g => Required<Collider>(g).enabled, (g, v) => Required<Collider>(g).enabled = v);
            MemberProperty("Renderer.enabled", g => Required<Renderer>(g).enabled, (g, v) => Required<Renderer>(g).enabled = v);
            Methods.Add("AudioSource.Play", g => Required<AudioSource>(g).Play());
            Methods.Add("AudioSource.Pause", g => Required<AudioSource>(g).Pause());
            Methods.Add("AudioSource.Stop", g => Required<AudioSource>(g).Stop());
            Methods.Add("Rigidbody.WakeUp", g => Required<Rigidbody>(g).WakeUp());
            Methods.Add("Rigidbody.Sleep", g => Required<Rigidbody>(g).Sleep());
            Methods.Add("ParticleSystem.Play", g => Required<ParticleSystem>(g).Play());
            Methods.Add("ParticleSystem.Stop", g => Required<ParticleSystem>(g).Stop());

            Property<UnityEngine.Animation, bool>("Animation", "AnimatePhysics", a => a.animatePhysics, (a, v) => a.animatePhysics = v);
            Add("Unity/Animator/MatchTarget", null, n =>
            {
                var animator = n.Component<Animator>(true);
                var part = n.Arg<string>(3);
                if (!Enum.TryParse<AvatarTarget>(part, true, out var target) || !Enum.IsDefined(typeof(AvatarTarget), target) || !animator.isHuman || !animator.applyRootMotion || animator.isMatchingTarget) return Status.Failure;
                var start = n.Arg<float>(6); var end = n.Arg<float>(7); var weights = n.Arg<Vector3>(4); var rotationWeight = n.Arg<float>(5);
                if (start < 0 || end > 1 || end <= start || rotationWeight < 0 || rotationWeight > 1 || weights.x < 0 || weights.x > 1 || weights.y < 0 || weights.y > 1 || weights.z < 0 || weights.z > 1) return Status.Failure;
                animator.MatchTarget(n.Arg<Vector3>(1), n.Arg<Quaternion>(2), target, new MatchTargetWeightMask(weights, rotationWeight), start, end);
                return Status.Success;
            }, ("target", typeof(GameObject)), ("position", typeof(Vector3)), ("rotation", typeof(Quaternion)), ("bodyPart", typeof(string)), ("positionWeight", typeof(Vector3)), ("rotationWeight", typeof(float)), ("start", typeof(float)), ("end", typeof(float)));
            Add("Unity/AudioSource/PlayOneShot", null, n => n.Services.LoadAsset(n, "audio", "oneShot"), ("target", typeof(GameObject)), ("address", typeof(string)), ("volume", typeof(float)));
            Add("Unity/AudioSource/SetAudioClip", null, n => n.Services.LoadAsset(n, "audio", "clip"), ("target", typeof(GameObject)), ("address", typeof(string)));
            Add("Unity/Light/SetCookie", null, n => n.Services.LoadAsset(n, "texture", "cookie"), ("target", typeof(GameObject)), ("address", typeof(string)));
            Add("Unity/Renderer/SetMaterial", null, n => n.Services.LoadAsset(n, "material", "material"), ("target", typeof(GameObject)), ("address", typeof(string)), ("slot", typeof(int)));
            Add("Unity/GameObject/Destroy", null, n => n.Services.DestroyEntity(n), ("target", typeof(GameObject)));
            Add("Unity/GameObject/DestroyImmediate", null, n => n.Services.DestroyEntity(n), ("target", typeof(GameObject)));
            Add("Unity/GameObject/GetComponent", typeof(Object), n =>
            {
                var component = BehaviorObjectTypes.Resolve(n.Target(), n.Arg<string>(1));
                n.Store(component); return Test(component != null);
            }, ("target", typeof(GameObject)), ("component", typeof(string)));
            Add("Unity/GameObject/Instantiate", typeof(GameObject), n => n.Services.Spawn(n), ("address", typeof(string)), ("position", typeof(Vector3)), ("rotation", typeof(Quaternion)));
            Add("Unity/GameObject/SendMessage", null, n =>
            {
                var entity = n.Services.Record(n.Target(), true);
                n.Services.EmitMessage(entity, n.Arg<string>(1), n.Arg<string>(2));
                return Status.Success;
            }, ("target", typeof(GameObject)), ("name", typeof(string)), ("payload", typeof(string)));
            Add("Unity/GameObject/SetActive", null, n => n.Services.Activate(n), ("target", typeof(GameObject)), ("value", typeof(bool)));
            Add("Unity/Transform/SetParent", null, n => n.Services.Parent(n), ("target", typeof(GameObject)), ("parent", typeof(GameObject)), ("worldPositionStays", typeof(bool)));
            Add("Unity/Time/SetTimeScale", null, n => n.Services.SetTimeScale(n), ("value", typeof(float)));
            Add("Unity/PlayerPrefs/DeleteAll", null, n => n.Services.Preferences(n, "clear", null));
            Add("Unity/PlayerPrefs/DeleteKey", null, n => n.Services.Preferences(n, "delete", null), ("key", typeof(string)));
            Add("Unity/PlayerPrefs/HasKey", null, n => n.Services.Preferences(n, "has", null), ("key", typeof(string)));
            Add("Unity/PlayerPrefs/Save", null, n => n.Services.Preferences(n, "save", null));
            foreach (var entry in new[] { ("Float", typeof(float)), ("Int", typeof(int)), ("String", typeof(string)) })
            {
                var type = entry.Item2;
                Add("Unity/PlayerPrefs/Get" + entry.Item1, type, n => n.Services.Preferences(n, "get", type), ("key", typeof(string)), ("default", type));
                Add("Unity/PlayerPrefs/Set" + entry.Item1, null, n => n.Services.Preferences(n, "set", type), ("key", typeof(string)), ("value", type));
            }
            Add("Unity/SharedVariables/CompareSharedObject", null, n => Test(n.Arg<Object>(0) == n.Arg<Object>(1)), ("a", typeof(Object)), ("b", typeof(Object)));
            Add("Unity/SharedVariables/CompareSharedObjectList", null, n => Test(CompareList(n.Arg<List<Object>>(0), n.Arg<List<Object>>(1))), ("a", typeof(List<Object>)), ("b", typeof(List<Object>)));
            Add("Unity/SharedVariables/SetSharedObject", typeof(Object), n => n.Store(n.Arg<Object>(0)), ("value", typeof(Object)));
            Add("Unity/SharedVariables/SetSharedObjectList", typeof(List<Object>), n => n.Store(new List<Object>(n.Arg<List<Object>>(0))), ("value", typeof(List<Object>)));
            Add("Unity/Vector2/GetXY", null, n => { var v = n.Arg<Vector2>(0); return n.StoreComponents(v.x, v.y); }, ("value", typeof(Vector2)));
            Add("Unity/Vector3/GetXYZ", null, n => { var v = n.Arg<Vector3>(0); return n.StoreComponents(v.x, v.y, v.z); }, ("value", typeof(Vector3)));
        }

        private static T Required<T>(GameObject target) where T : Component => target.GetComponent<T>() ?? throw new InvalidOperationException("Component not found: " + typeof(T).Name);
        private static void MemberProperty<T>(string name, Func<GameObject, T> get, Action<GameObject, T> set = null)
        {
            Members.Add(name, new Member { Type = typeof(T), Read = target => get(target), Write = set == null ? null : (target, value) => set(target, (T)value) });
        }
        private static Status PropertyAccess(CoreTaskNode node, string operation)
        {
            if (!Members.TryGetValue(node.Arg<string>(1), out var member)) return Status.Failure;
            var type = operation == "get" ? node.Output.Type : node.Arguments[2].Type;
            if (member.Type != type) return Status.Failure;
            var target = node.Target(operation == "set");
            if (operation == "get") return node.Store(member.Read(target));
            if (operation == "compare") return Test(CompareValue(member.Read(target), node.Arguments[2].ObjectValue, node.Arg<string>(3)));
            if (member.Write == null) return Status.Failure;
            member.Write(target, node.Arguments[2].ObjectValue);
            return Status.Success;
        }
        internal static bool CompareValue(object a, object b, string op)
        {
            var equal = a is Object || b is Object ? (a as Object) == (b as Object) : Equals(a, b);
            if (op == "eq") return equal;
            if (op == "ne") return !equal;
            int comparison;
            if (a is float f && b is float g) comparison = f.CompareTo(g);
            else if (a is int i && b is int j) comparison = i.CompareTo(j);
            else throw new ArgumentException("Ordering requires matching numeric operands.");
            return op switch { "gt" => comparison > 0, "lt" => comparison < 0, "ge" => comparison >= 0, "le" => comparison <= 0, _ => throw new ArgumentException("Unknown comparison operator.") };
        }
    }
}
