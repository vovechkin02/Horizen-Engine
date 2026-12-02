using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.Playables;
using Status = Unity.Behavior.Node.Status;

namespace Horizen.Gameplay.Behaviors.Tasks
{
    internal static partial class CoreTaskCatalog
    {
        private static void RegisterExtra()
        {
            Add("Unity/GameObject/FindGameObjectsWithTag", typeof(List<GameObject>), n =>
            {
                var found = GameObject.FindGameObjectsWithTag(n.Arg<string>(0));
                return found.Length > 128 ? Status.Failure : n.Store(new List<GameObject>(found));
            }, ("tag", typeof(string)));
            Add("Unity/SharedVariables/SetSharedGameObjectList", typeof(List<GameObject>), n => n.Store(new List<GameObject>(n.Arg<List<GameObject>>(0))), ("value", typeof(List<GameObject>)));
            Add("Unity/SharedVariables/SetSharedTransformList", typeof(List<Transform>), n => n.Store(new List<Transform>(n.Arg<List<Transform>>(0))), ("value", typeof(List<Transform>)));
            Add("Unity/SharedVariables/SetSharedTransform", typeof(Transform), n => n.Store(n.Arg<Transform>(0)), ("value", typeof(Transform)));
            Add("Unity/SharedVariables/CompareSharedTransform", null, n => Test(n.Arg<Transform>(0) == n.Arg<Transform>(1)), ("a", typeof(Transform)), ("b", typeof(Transform)));
            Add("Unity/SharedVariables/CompareSharedGameObjectList", null, n => Test(CompareList(n.Arg<List<GameObject>>(0), n.Arg<List<GameObject>>(1))), ("a", typeof(List<GameObject>)), ("b", typeof(List<GameObject>)));
            Add("Unity/SharedVariables/CompareSharedTransformList", null, n => Test(CompareList(n.Arg<List<Transform>>(0), n.Arg<List<Transform>>(1))), ("a", typeof(List<Transform>)), ("b", typeof(List<Transform>)));
            Add("Unity/SharedVariables/SharedGameObjectToTransform", typeof(Transform), n => n.Store(n.Arg<GameObject>(0) == null ? null : n.Arg<GameObject>(0).transform), ("value", typeof(GameObject)));
            Add("Unity/SharedVariables/SharedTransformToGameObject", typeof(GameObject), n => n.Store(n.Arg<Transform>(0) == null ? null : n.Arg<Transform>(0).gameObject), ("value", typeof(Transform)));
            Add("Unity/SharedVariables/SharedGameObjectsToGameObjectList", typeof(List<GameObject>), n => n.Arg<List<GameObject>>(0).Count == 0 ? Status.Failure : n.Store(new List<GameObject>(n.Arg<List<GameObject>>(0))), ("value", typeof(List<GameObject>)));
            Add("Unity/SharedVariables/SharedTransformsToTransformList", typeof(List<Transform>), n => n.Arg<List<Transform>>(0).Count == 0 ? Status.Failure : n.Store(new List<Transform>(n.Arg<List<Transform>>(0))), ("value", typeof(List<Transform>)));

            Add("Unity/Animation/SetWrapMode", null, n => Done(() => n.Component<UnityEngine.Animation>(true).wrapMode = EnumValue<WrapMode>(n.Arg<string>(1))), ("target", typeof(GameObject)), ("value", typeof(string)));
            Add("Unity/AudioSource/SetRolloffMode", null, n => Done(() => n.Component<AudioSource>(true).rolloffMode = EnumValue<AudioRolloffMode>(n.Arg<string>(1))), ("target", typeof(GameObject)), ("value", typeof(string)));
            Add("Unity/AudioSource/SetVelocityUpdateMode", null, n => Done(() => n.Component<AudioSource>(true).velocityUpdateMode = EnumValue<AudioVelocityUpdateMode>(n.Arg<string>(1))), ("target", typeof(GameObject)), ("value", typeof(string)));
            Add("Unity/AudioSource/PlayScheduled", null, n => Done(() => n.Component<AudioSource>(true).PlayScheduled(n.Arg<float>(1))), ("target", typeof(GameObject)), ("value", typeof(float)));
            Add("Unity/AudioSource/SetScheduledStartTime", null, n => Done(() => n.Component<AudioSource>(true).SetScheduledStartTime(n.Arg<float>(1))), ("target", typeof(GameObject)), ("value", typeof(float)));
            Add("Unity/AudioSource/SetScheduledEndTime", null, n => Done(() => n.Component<AudioSource>(true).SetScheduledEndTime(n.Arg<float>(1))), ("target", typeof(GameObject)), ("value", typeof(float)));
            Add("Unity/Light/SetShadows", null, n => Done(() => n.Component<Light>(true).shadows = EnumValue<LightShadows>(n.Arg<string>(1))), ("target", typeof(GameObject)), ("value", typeof(string)));
            Add("Unity/Light/SetType", null, n => Done(() => n.Component<Light>(true).type = EnumValue<LightType>(n.Arg<string>(1))), ("target", typeof(GameObject)), ("value", typeof(string)));
            Add("Unity/Rigidbody/SetConstraints", null, n => Done(() => n.Component<Rigidbody>(true).constraints = EnumValue<RigidbodyConstraints>(n.Arg<string>(1))), ("target", typeof(GameObject)), ("value", typeof(string)));
            Add("Unity/Rigidbody2D/GetRigidbodyType", typeof(string), n => n.Store(n.Component<Rigidbody2D>().bodyType.ToString()), ("target", typeof(GameObject)));
            Add("Unity/Rigidbody2D/SetRigidbodyType", null, n => Done(() => n.Component<Rigidbody2D>(true).bodyType = EnumValue<RigidbodyType2D>(n.Arg<string>(1))), ("target", typeof(GameObject)), ("value", typeof(string)));
            Add("Unity/Rigidbody2D/GetGravtyScale", typeof(float), n => n.Store(n.Component<Rigidbody2D>().gravityScale), ("target", typeof(GameObject)));
            Add("Unity/Behaviour/GetEnabled", typeof(bool), n => n.Store(SelectBehaviour(n.Target(), n.Arg<string>(1)).enabled), ("target", typeof(GameObject)), ("component", typeof(string)));
            Add("Unity/Behaviour/IsEnabled", null, n => Test(SelectBehaviour(n.Target(), n.Arg<string>(1)).enabled), ("target", typeof(GameObject)), ("component", typeof(string)));
            Add("Unity/Behaviour/SetEnabled", null, n => Done(() => SelectBehaviour(n.Target(true), n.Arg<string>(1)).enabled = n.Arg<bool>(2)), ("target", typeof(GameObject)), ("component", typeof(string)), ("value", typeof(bool)));
            ComponentTest<PlayableDirector>("Unity/Timeline/IsPlaying", x => x.state == PlayState.Playing);
            ComponentTest<PlayableDirector>("Unity/Timeline/IsPaused", x => x.state == PlayState.Paused);
            ComponentCall<PlayableDirector>("Unity/Timeline/Play", x => x.Play());
            ComponentCall<PlayableDirector>("Unity/Timeline/Pause", x => x.Pause());
            ComponentCall<PlayableDirector>("Unity/Timeline/Resume", x => x.Resume());
            ComponentCall<PlayableDirector>("Unity/Timeline/Stop", x => x.Stop());
            Add("Unity/Input/GetMousePosition", typeof(Vector2), n => Mouse.current == null ? Status.Failure : n.Store(Mouse.current.position.ReadValue()));
            Add("Unity/Input/GetAcceleration", typeof(Vector3), n => Accelerometer.current == null || !Accelerometer.current.enabled ? Status.Failure : n.Store(Accelerometer.current.acceleration.ReadValue()));
            Add("Unity/Input/GetKey", null, n => Test(KeyControl(n.Arg<string>(0)).isPressed), ("key", typeof(string)));
            Add("Unity/Input/IsKeyDown", null, n => Test(KeyControl(n.Arg<string>(0)).wasPressedThisFrame), ("key", typeof(string)));
            Add("Unity/Input/IsKeyUp", null, n => Test(KeyControl(n.Arg<string>(0)).wasReleasedThisFrame), ("key", typeof(string)));
            Add("Unity/Input/GetMouseButton", null, n => Test(MouseButton(n.Arg<int>(0)).isPressed), ("button", typeof(int)));
            Add("Unity/Input/IsMouseDown", null, n => Test(MouseButton(n.Arg<int>(0)).wasPressedThisFrame), ("button", typeof(int)));
            Add("Unity/Input/IsMouseUp", null, n => Test(MouseButton(n.Arg<int>(0)).wasReleasedThisFrame), ("button", typeof(int)));
            Add("Unity/Input/GetAxis", typeof(float), n => n.Store(InputActionFor(n).ReadValue<float>()), ("target", typeof(GameObject)), ("action", typeof(string)));
            Add("Unity/Input/GetAxisRaw", typeof(float), n => n.Store(InputActionFor(n).ReadValue<float>()), ("target", typeof(GameObject)), ("action", typeof(string)));
            Add("Unity/Input/GetButton", null, n => Test(InputActionFor(n).IsPressed()), ("target", typeof(GameObject)), ("action", typeof(string)));
            Add("Unity/Input/IsButtonDown", null, n => Test(InputActionFor(n).WasPressedThisFrame()), ("target", typeof(GameObject)), ("action", typeof(string)));
            Add("Unity/Input/IsButtonUp", null, n => Test(InputActionFor(n).WasReleasedThisFrame()), ("target", typeof(GameObject)), ("action", typeof(string)));
            Add("Unity/Debug/LogValue", null, n => Done(() => Debug.Log(n.Arg<string>(0))), ("value", typeof(string)));
            Add("Unity/String/GetRandomString", typeof(string), n => n.Store(RandomString(n.Arg<int>(0))), ("length", typeof(int)));
        }

        private static bool CompareList<T>(List<T> a, List<T> b) where T : UnityEngine.Object
        {
            if (a == null || b == null) return a == b;
            if (a.Count != b.Count) return false;
            for (var i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private static T EnumValue<T>(string value) where T : struct, Enum
        {
            if (!Enum.TryParse<T>(value, true, out var result) || !Enum.IsDefined(typeof(T), result)) throw new ArgumentException("Unknown enum member: " + value);
            return result;
        }
        private static UnityEngine.Behaviour SelectBehaviour(GameObject target, string name)
        {
            UnityEngine.Behaviour component = name switch
            {
                "light" => target.GetComponent<Light>(), "audioSource" => target.GetComponent<AudioSource>(),
                "animator" => target.GetComponent<Animator>(), "camera" => target.GetComponent<Camera>(),
                _ => throw new ArgumentException("Unsupported Behaviour component.")
            };
            return component != null ? component : throw new InvalidOperationException("Component not found.");
        }
        private static UnityEngine.InputSystem.Controls.KeyControl KeyControl(string name)
        {
            if (Keyboard.current == null) throw new InvalidOperationException("No keyboard.");
            return Keyboard.current[EnumValue<Key>(name)];
        }
        private static UnityEngine.InputSystem.Controls.ButtonControl MouseButton(int index)
        {
            if (Mouse.current == null) throw new InvalidOperationException("No mouse.");
            return index switch { 0 => Mouse.current.leftButton, 1 => Mouse.current.rightButton, 2 => Mouse.current.middleButton, _ => throw new ArgumentException("Invalid mouse button.") };
        }
        private static InputAction InputActionFor(CoreTaskNode node)
        {
            var input = node.Component<PlayerInput>();
            var action = input.actions?.FindAction(node.Arg<string>(1), false);
            if (action == null || !action.enabled) throw new InvalidOperationException("Input action is absent or disabled.");
            return action;
        }
        private static string RandomString(int length)
        {
            if (length < 0 || length > 4096) throw new ArgumentException("Invalid string length.");
            const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
            var buffer = new char[length];
            for (var i = 0; i < buffer.Length; i++) buffer[i] = alphabet[UnityEngine.Random.Range(0, alphabet.Length)];
            return new string(buffer);
        }
    }
}
