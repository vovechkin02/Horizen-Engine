using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Horizen.Editor
{
    /// <summary>Registers a repeatable Input System sample asset without replacing existing project input settings.</summary>
    internal static class StageNineSampleSetup
    {
        private const string Path = "Assets/Horizen/Samples/Stage9Controls.inputactions";
        private const string Address = "input/horizen-sample";

        internal static void Setup(AddressableAssetSettings settings)
        {
            if (!File.Exists(Path))
            {
                var asset = ScriptableObject.CreateInstance<InputActionAsset>();
                try
                {
                    var gameplay = new InputActionMap("Gameplay");
                    gameplay.AddAction("Horizontal", InputActionType.Value)
                        .AddCompositeBinding("1DAxis").With("Negative", "<Keyboard>/a").With("Positive", "<Keyboard>/d");
                    gameplay.AddAction("Vertical", InputActionType.Value)
                        .AddCompositeBinding("1DAxis").With("Negative", "<Keyboard>/s").With("Positive", "<Keyboard>/w");
                    gameplay.AddAction("Mouse X", InputActionType.Value, "<Mouse>/delta/x");
                    gameplay.AddAction("Mouse Y", InputActionType.Value, "<Mouse>/delta/y");
                    gameplay.AddAction("Jump", InputActionType.Button, "<Keyboard>/space");
                    gameplay.AddAction("Fire1", InputActionType.Button, "<Mouse>/leftButton");
                    gameplay.AddAction("Fire2", InputActionType.Button, "<Mouse>/rightButton");
                    asset.AddActionMap(gameplay);
                    File.WriteAllText(Path, asset.ToJson());
                }
                finally { UnityEngine.Object.DestroyImmediate(asset); }
                AssetDatabase.ImportAsset(Path, ImportAssetOptions.ForceSynchronousImport);
            }
            var actions = AssetDatabase.LoadAssetAtPath<InputActionAsset>(Path);
            if (actions == null || actions.FindAction("Gameplay/Jump", false) == null) throw new InvalidOperationException("Invalid Stage 9 sample input asset.");
            Register(settings, Path, Address);
            SetupAnimation(settings);
            SetupLocalPlayerInput(settings);
        }

        /// <summary>Creates a dedicated gamepad-only fixture without changing existing sample bindings.</summary>
        private static void SetupLocalPlayerInput(AddressableAssetSettings settings)
        {
            const string path = "Assets/Horizen/Samples/LocalPlayerGamepad.inputactions";
            if (!File.Exists(path))
            {
                var asset = ScriptableObject.CreateInstance<InputActionAsset>();
                try
                {
                    var map = new InputActionMap("Gameplay");
                    map.AddAction("Horizontal", InputActionType.Value, "<Gamepad>/leftStick/x", groups: "Gamepad");
                    map.AddAction("Vertical", InputActionType.Value, "<Gamepad>/leftStick/y", groups: "Gamepad");
                    map.AddAction("Mouse X", InputActionType.Value, "<Gamepad>/rightStick/x", groups: "Gamepad");
                    map.AddAction("Mouse Y", InputActionType.Value, "<Gamepad>/rightStick/y", groups: "Gamepad");
                    map.AddAction("Jump", InputActionType.Button, "<Gamepad>/buttonSouth", groups: "Gamepad");
                    map.AddAction("Fire1", InputActionType.Button, "<Gamepad>/rightTrigger", groups: "Gamepad");
                    map.AddAction("Fire2", InputActionType.Button, "<Gamepad>/leftTrigger", groups: "Gamepad");
                    asset.AddActionMap(map); asset.AddControlScheme("Gamepad").WithRequiredDevice("<Gamepad>");
                    File.WriteAllText(path, asset.ToJson());
                }
                finally { UnityEngine.Object.DestroyImmediate(asset); }
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            }
            var actions = AssetDatabase.LoadAssetAtPath<InputActionAsset>(path);
            if (actions == null || !actions.controlSchemes.Any(scheme => scheme.name == "Gamepad")) throw new InvalidOperationException("Invalid local player fixture.");
            Register(settings, path, "input/horizen-local-gamepad");
        }

        private static void Register(AddressableAssetSettings settings, string path, string address)
        {
            var guid = AssetDatabase.AssetPathToGUID(path);
            if (settings.groups.Where(group => group != null).SelectMany(group => group.entries).Any(entry => entry.address == address && entry.guid != guid))
                throw new InvalidOperationException("Conflicting sample input address: " + address);
            var entry = settings.FindAssetEntry(guid) ?? settings.CreateOrMoveEntry(guid, settings.DefaultGroup);
            entry.SetAddress(address, true);
            EditorUtility.SetDirty(entry.parentGroup);
        }
        private static void SetupAnimation(AddressableAssetSettings settings)
        {
            const string idlePath = "Assets/Horizen/Samples/Stage9Idle.anim";
            const string runPath = "Assets/Horizen/Samples/Stage9Run.anim";
            const string controllerPath = "Assets/Horizen/Samples/Stage9.controller";
            var idle = Clip(idlePath, "Stage9Idle", 0);
            var run = Clip(runPath, "Stage9Run", 1);
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
            if (controller == null)
            {
                if (File.Exists(controllerPath)) throw new InvalidOperationException("Invalid sample controller asset.");
                controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
                controller.AddParameter("Game_Value", AnimatorControllerParameterType.Float);
                controller.AddParameter("Game_Flag", AnimatorControllerParameterType.Bool);
                controller.AddParameter("Game_Pulse", AnimatorControllerParameterType.Trigger);
                var machine = controller.layers[0].stateMachine;
                var idleState = machine.AddState("Idle"); idleState.motion = idle; machine.defaultState = idleState;
                var runState = machine.AddState("Run"); runState.motion = run;
                EditorUtility.SetDirty(controller);
            }
            Register(settings, controllerPath, "animation/horizen-sample-controller");
            Register(settings, runPath, "animation/horizen-sample-run");
        }

        private static AnimationClip Clip(string path, string name, float value)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (clip != null) return clip;
            if (File.Exists(path)) throw new InvalidOperationException("Invalid sample animation clip.");
            clip = new AnimationClip { name = name };
            clip.SetCurve("", typeof(Transform), "localPosition.x", AnimationCurve.Constant(0, 1, value));
            AssetDatabase.CreateAsset(clip, path);
            return clip;
        }
    }
}
