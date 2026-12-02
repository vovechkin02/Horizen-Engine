using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Assets;
using Horizen.Characters;
using Horizen.Entities;
using Horizen.Networking;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Camera;
using Opsive.UltimateCharacterController.Camera.ViewTypes;
using Opsive.UltimateCharacterController.Character;
using UnityEngine;
using UnityEngine.InputSystem;
using NativeEvents = Opsive.Shared.Events.EventHandler;
using NativeCamera = UnityEngine.Camera;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay.Cameras
{
    /// <summary>Manages scoped cameras and a managed local possessions without replacing the native simulation.</summary>
    internal sealed partial class CameraService : IDisposable
    {
        private readonly Script script;
        private readonly EntityService entities;
        private readonly CharacterService characters;
        private readonly AssetService assets;
        private readonly LuaScheduler scheduler;
        private readonly Func<CallbackArguments, int, ResourceScope> scope;
        private readonly Dictionary<long, Record> cameras = new Dictionary<long, Record>();
        private Record active;
        private Record possessed;
        private bool disposed;
        internal Action<CharacterService.Record> BeforeRelease;
        private static readonly Dictionary<string, string> Views = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["firstPersonCombat"] = "FirstPersonController.Camera.ViewTypes.Combat",
            ["firstPersonFreeLook"] = "FirstPersonController.Camera.ViewTypes.FreeLook",
            ["firstPersonTransformLook"] = "FirstPersonController.Camera.ViewTypes.TransformLook",
            ["thirdPersonAdventure"] = "ThirdPersonController.Camera.ViewTypes.Adventure",
            ["thirdPersonCombat"] = "ThirdPersonController.Camera.ViewTypes.Combat",
            ["thirdPersonTopDown"] = "ThirdPersonController.Camera.ViewTypes.TopDown"
        };

        internal CameraService(Script script, EntityService entities, CharacterService characters, AssetService assets,
            LuaScheduler scheduler, Func<CallbackArguments, int, ResourceScope> scope)
        {
            this.script = script;
            this.entities = entities;
            this.characters = characters;
            this.assets = assets;
            this.scheduler = scheduler;
            this.scope = scope;
        }

        private static Type ViewTypeFor(string name)
        {
            if (!Views.TryGetValue(name, out var suffix)) throw new ArgumentException("Unknown view type: " + name);
            var type = typeof(CameraController).Assembly.GetType("Opsive.UltimateCharacterController." + suffix);
            if (type == null || type.IsAbstract || !typeof(ViewType).IsAssignableFrom(type)) throw new ArgumentException("View type is not installed: " + name);
            return type;
        }

        private static string ViewName(ViewType value)
        {
            foreach (var pair in Views)
                if (value.GetType().FullName == "Opsive.UltimateCharacterController." + pair.Value) return pair.Key;
            return value.GetType().Name;
        }

        private static bool Flag(Table options, string key, bool fallback = false) => options.Get(key).IsNil() ? fallback : Boolean(options.Get(key));
        private static string Text(Table options, string key, string fallback) => options.Get(key).IsNil() ? fallback : String(options.Get(key));
        private static float Range(DynValue value, float min, float max)
        {
            var number = Number(value);
            if (number < min || number > max) throw new ArgumentException("Number outside permitted range.");
            return number;
        }

        internal void Register()
        {
            var module = new Table(script);
            script.Globals.Set("Camera", DynValue.NewTable(module));
            Bind(module, "create", 0, 2, a => Create(a.Count == 0 || a[0].IsNil() ? new Table(script) : Table(a[0]), scope(a, 1)));
            Bind(module, "attach", 1, 1, a => RegisterCamera(entities.Resolve(a[0])).Entity.Handle);
            Bind(module, "spawn", 1, 2, a => Spawn(String(a[0]), entities.CreationScope(scope(a, 1))));
            Bind(module, "getAll", 0, 0, a =>
            {
                var list = new Table(script); var index = 0;
                foreach (var camera in cameras.Values) if (camera.Alive) list.Set(++index, camera.Entity.Handle);
                return DynValue.NewTable(list);
            });
            Bind(module, "getViewTypes", 0, 0, a =>
            {
                var list = new Table(script); var index = 0;
                foreach (var name in Views.Keys)
                {
                    try { ViewTypeFor(name); list.Set(++index, DynValue.NewString(name)); }
                    catch (ArgumentException) { }
                }
                return DynValue.NewTable(list);
            });
            RegisterLayouts(module);
            RegisterLocalPossession(module);
            Bind(module, "getActive", 0, 0, a => active?.Alive == true ? active.Entity.Handle : DynValue.Nil);
            Bind(module, "setActive", 1, 1, a => { Activate(Resolve(a[0])); return DynValue.Nil; });
            Bind(module, "possess", 2, 2, a => { Follow(Resolve(a[0]), characters.Resolve(a[1]), true); return DynValue.True; });
            Bind(module, "release", 0, 0, a => { foreach (var record in cameras.Values.ToArray()) if (record.Input != null) Detach(record); return DynValue.Nil; });
            Bind(module, "getPossessed", 0, 0, a => possessed?.Target?.Alive == true ? possessed.Target.Entity.Handle : DynValue.Nil);
        }

        private DynValue Spawn(string address, ResourceScope owner)
        {
            ExecutionPolicy.RequireGlobalMutation("Camera.spawn");
            var staging = owner.CreateChild("camera-load");
            GameObject clone = null;
            EntityRecord entity = null;
            var committed = false;
            try
            {
                var load = assets.Load(address, "prefab", staging);
                return scheduler.Token(scheduler.CreateOperation(staging, operation =>
                {
                    if (!load.IsDone) return;
                    if (load.Error != null) throw new InvalidOperationException(load.Error);
                    var lease = assets.Resolve(load.Result);
                    var prefab = lease.Value as GameObject;
                    Horizen.Networking.NetworkAuthority.RequireLocalHierarchy(prefab);
                    if (prefab == null || prefab.GetComponent<NativeCamera>() == null) throw new ArgumentException("Expected a prefab with a root Camera.");
                    var native = prefab.GetComponent<CameraController>();
                    if (native != null && (native.InitCharacterOnAwake || native.Character != null)) throw new ArgumentException("Authored native camera must disable automatic character attachment.");
                    var parent = new GameObject("Horizen Camera Staging"); parent.SetActive(false);
                    try { clone = UnityEngine.Object.Instantiate(prefab, parent.transform, false); clone.SetActive(false); clone.transform.SetParent(null, false); }
                    finally { EntityService.DestroyObject(parent); }
                    entity = entities.Register(clone, owner, true);
                    lease.TransferTo(entity.Scope);
                    var controller = clone.GetComponent<CameraController>(); if (controller != null) controller.enabled = false;
                    clone.GetComponent<NativeCamera>().enabled = false;
                    var listener = clone.GetComponent<AudioListener>(); if (listener != null) listener.enabled = false;
                    clone.SetActive(true);
                    var record = RegisterCamera(entity);
                    Activate(record);
                    committed = true;
                    operation.Complete(entity.Handle);
                }, () =>
                {
                    try { if (!committed) { if (entity != null) entities.RequestDestroy(entity); else if (clone != null) EntityService.DestroyObject(clone); } }
                    finally { staging.Dispose(); }
                }));
            }
            catch { staging.Dispose(); throw; }
        }

        private DynValue Create(Table options, ResourceScope owner)
        {
            if (Flag(options, "active", true)) ExecutionPolicy.RequireGlobalMutation("Camera.create active");
            var entity = entities.Create(Text(options, "name", "Camera"), entities.CreationScope(owner), false);
            try
            {
                var root = entity.Object;
                var camera = root.AddComponent<NativeCamera>();
                camera.enabled = false;
                camera.fieldOfView = options.Get("fieldOfView").IsNil() ? 60 : Range(options.Get("fieldOfView"), 1, 179);
                if (!options.Get("position").IsNil()) root.transform.position = Vector(options.Get("position"));
                if (!options.Get("rotation").IsNil()) root.transform.rotation = Rotation(options.Get("rotation"));
                if (Flag(options, "audioListener")) root.AddComponent<AudioListener>().enabled = false;
                if (Flag(options, "ucc"))
                {
                    if (!Application.isPlaying) throw new InvalidOperationException("UCC cameras require Play Mode.");
                    var names = options.Get("viewTypes");
                    var types = new List<ViewType>();
                    if (names.IsNil()) types.Add((ViewType)Activator.CreateInstance(ViewTypeFor("firstPersonCombat")));
                    else
                    {
                        var list = Table(names);
                        if (list.Length < 1 || list.Length > 8) throw new ArgumentException("Expected 1–8 view types.");
                        for (var i = 1; i <= list.Length; i++) types.Add((ViewType)Activator.CreateInstance(ViewTypeFor(String(list.Get(i)))));
                    }
                    if (types.Select(t => t.GetType()).Distinct().Count() != types.Count) throw new ArgumentException("Duplicate view types.");
                    // ViewType field-of-view setters require initialized native camera and character references.
                    var controller = root.AddComponent<CameraController>();
                    controller.enabled = false;
                    controller.InitCharacterOnAwake = false;
                    controller.ViewTypes = types.ToArray();
                    var first = types.FirstOrDefault(t => t.FirstPersonPerspective);
                    var third = types.FirstOrDefault(t => !t.FirstPersonPerspective);
                    if (first != null) controller.FirstPersonViewTypeFullName = first.GetType().FullName;
                    if (third != null) controller.ThirdPersonViewTypeFullName = third.GetType().FullName;
                    if (Flag(options, "playerInput")) root.AddComponent<CameraControllerHandler>();
                }
                root.SetActive(true);
                var record = RegisterCamera(entity);
                record.DesiredFieldOfView = camera.fieldOfView;
                if (Flag(options, "active", true)) Activate(record);
                return entity.Handle;
            }
            catch { entities.RequestDestroy(entity); throw; }
        }

        private Record RegisterCamera(EntityRecord entity)
        {
            Horizen.Networking.NetworkAuthority.RequireOffline(entity.Object);
            if (disposed) throw new ObjectDisposedException(nameof(CameraService));
            if (cameras.TryGetValue(entity.Id, out var existing)) return existing;
            var camera = entity.Object.GetComponent<NativeCamera>();
            if (camera == null) throw new ArgumentException("Entity has no root Camera component.");
            ExecutionPolicy.RequireAllocation(entity.Scope);
            var record = new Record(entity, camera, entity.Object.GetComponent<CameraController>(), entity.Object.GetComponent<CameraControllerHandler>());
            if (record.Controller != null && record.Controller.Character != null)
                throw new InvalidOperationException("Detach the authored UCC camera before registering it.");
            cameras.Add(entity.Id, record);
            if (record.Controller != null)
            {
                record.ViewChanged = (view, enabled) => Emit(record, "cameraViewChanged", () =>
                {
                    var payload = new Table(script); payload.Set("view", DynValue.NewString(ViewName(view)));
                    payload.Set("active", DynValue.NewBoolean(enabled)); payload.Set("firstPerson", DynValue.NewBoolean(view.FirstPersonPerspective));
                    return DynValue.NewTable(payload);
                });
                record.ZoomChanged = enabled => Emit(record, "cameraZoomChanged", () => DynValue.NewBoolean(enabled));
                NativeEvents.RegisterEvent<ViewType, bool>(entity.Object, "OnCameraChangeViewTypes", record.OnViewChanged);
                NativeEvents.RegisterEvent<bool>(entity.Object, "OnCameraZoom", record.OnZoomChanged);
            }
            entity.Scope.Track(new Release(() => Remove(record)));
            BindCamera(record);
            return record;
        }

        private Record Resolve(DynValue value)
        {
            var entity = entities.Resolve(value);
            if (!cameras.TryGetValue(entity.Id, out var record) || !record.Alive) throw new ScriptRuntimeException("Expected a registered live camera.");
            return record;
        }

        private void Activate(Record record)
        {
            if (!record.Alive || !record.Entity.Object.activeInHierarchy) throw new InvalidOperationException("Activate the camera entity first.");
            ClearLayout();
            if (active != record) ClearStack();
            if (active != null && active != record && active.Alive) SetRender(active, false);
            SetRender(record, true);
            active = record;
        }

        private static void SetRender(Record record, bool enabled)
        {
            record.Camera.enabled = enabled;
            var listener = record.Entity.Object.GetComponent<AudioListener>();
            if (listener != null) listener.enabled = enabled;
        }

        private static void CheckNative(Record record)
        {
            if (!Application.isPlaying || record.Controller == null || record.Controller.ActiveViewType == null || !record.Entity.Object.activeInHierarchy)
                throw new InvalidOperationException("An active initialized native UCC camera is required.");
        }

        private void Follow(Record camera, CharacterService.Record target, bool possession, bool local = false)
        {
            CheckNative(camera);
            NetworkAuthority.RequireScriptMutation(camera.Entity);
            NetworkAuthority.RequireScriptMutation(target.Entity);
            target.Control.CheckMutation();
            if (target.Entity.Object.scene != camera.Entity.Object.scene && !camera.Entity.Owned)
                throw new InvalidOperationException("Cross-scene following requires an engine-owned camera.");
            var handler = target.Entity.Object.GetComponent<UltimateCharacterLocomotionHandler>();
            var input = Horizen.Gameplay.Inputs.InputService.FindPlayerInput(target.Entity.Object);
            if (possession && (handler == null || input == null || camera.Handler == null || !input.isActiveAndEnabled))
                throw new InvalidOperationException("Possession requires an initialized player character, Unity PlayerInput and a camera created with playerInput=true.");
            if (!possession && camera.Handler != null) throw new InvalidOperationException("Use possess for a player-input camera; use a camera without a handler for AI following.");
            var perspective = camera.Controller.ActiveViewType.FirstPersonPerspective;
            if (!target.Locomotion.MovementTypes.Any(t => t != null && t.FirstPersonPerspective == perspective))
                throw new InvalidOperationException("Character does not support the camera perspective.");
            var previousLook = target.Locomotion.LookSource;
            if (previousLook is CameraController existing && existing != camera.Controller && !cameras.Values.Any(c => c.Controller == existing && c.Target == target))
                throw new InvalidOperationException("Character is attached to an unmanaged camera.");
            foreach (var other in cameras.Values.ToArray()) if (other != camera && other.Target == target) Detach(other);
            if (possession && !local)
                foreach (var other in cameras.Values.ToArray()) if (other != camera && other.Input != null) Detach(other);
            Detach(camera);
            previousLook = target.Locomotion.LookSource;
            camera.Target = target;
            camera.PriorLook = previousLook;
            camera.Input = possession ? input : null;
            camera.LocalPossession = local;
            try
            {
                camera.Controller.Character = target.Entity.Object;
                if (camera.Controller.Character != target.Entity.Object) throw new InvalidOperationException("Native camera refused attachment.");
                ApplyFieldOfView(camera);
                camera.TargetRegistration = target.Entity.Scope.Track(new Release(() => Detach(camera)));
                if (possession)
                {
                    if (!local || active == camera || possessed == null) possessed = camera;
                    input.ActivateInput();
                    NativeEvents.ExecuteEvent<bool>(target.Entity.Object, "OnEnableGameplayInput", true);
                    if (!local) Activate(camera);
                }
                entities.Events.Emit("global:camera.attached", target.Entity.Handle);
            }
            catch { Detach(camera); throw; }
        }

        private void Detach(Record camera)
        {
            var target = camera.Target;
            if (target == null) return;
            camera.Target = null;
            camera.TargetRegistration?.Dispose(); camera.TargetRegistration = null;
            if (possessed == camera) possessed = null;
            try
            {
                if (camera.Input != null)
                {
                    BeforeRelease?.Invoke(target);
                    var handler = target.Entity.Object == null ? null : target.Entity.Object.GetComponent<UltimateCharacterLocomotionHandler>();
                    if (handler != null) { handler.OverrideInput = false; handler.OverriddenHorizontalMovement = 0; handler.OverriddenForwardMovement = 0; handler.OverriddenLookVector = Vector2.zero; }
                    camera.Input.DeactivateInput();
                    if (target.Entity.Object != null) NativeEvents.ExecuteEvent<bool>(target.Entity.Object, "OnEnableGameplayInput", false);
                }
                if (camera.Controller != null && camera.Controller.Character != null) camera.Controller.Character = null;
            }
            finally
            {
                if (target.Entity.Object != null && target.Alive)
                {
                    var previous = camera.PriorLook;
                    if (previous == null || (previous is UnityEngine.Object nativeObject && nativeObject == null))
                    {
                        if (!target.Entity.Object.TryGetComponent<DetachedLookSource>(out var fallback))
                            fallback = target.Entity.Object.AddComponent<DetachedLookSource>();
                        previous = fallback;
                    }
                    NativeEvents.ExecuteEvent<ILookSource>(target.Entity.Object, "OnCharacterAttachLookSource", previous);
                }
                camera.PriorLook = null; camera.Input = null; camera.LocalPossession = false;
            }
        }

        private void Emit(Record record, string name, Func<DynValue> payload)
        {
            if (!record.Alive || disposed) return;
            try { entities.Events.Emit(record.Entity.Id + ":" + name, payload()); }
            catch (Exception exception) { Debug.LogWarning("Horizen camera event: " + exception.Message); }
        }

        private void Remove(Record record)
        {
            if (!cameras.ContainsKey(record.Entity.Id)) return;
            if (layout.Any(entry => entry.Camera == record)) ClearLayout();
            trackers.Remove(record);
            if (stackBase == record || stackOverlays.Any(item => item.Record == record)) ClearStack();
            try
            {
                if (record.Entity.Object != null && record.ViewChanged != null)
                {
                    NativeEvents.UnregisterEvent<ViewType, bool>(record.Entity.Object, "OnCameraChangeViewTypes", record.OnViewChanged);
                    NativeEvents.UnregisterEvent<bool>(record.Entity.Object, "OnCameraZoom", record.OnZoomChanged);
                }
                Detach(record);
            }
            finally
            {
                if (!record.Entity.Owned && record.Camera != null)
                {
                    record.Camera.enabled = record.InitialRender;
                    var listener = record.Entity.Object.GetComponent<AudioListener>();
                    if (listener != null) listener.enabled = record.InitialListener;
                }
                cameras.Remove(record.Entity.Id); if (active == record) active = null;
            }
        }

        internal void Poll()
        {
            PollLayouts();
            PollLocalPossessions();
            if (stackBase != null && (!stackBase.Alive || stackOverlays.Any(item => !item.Record.Alive))) ClearStack();
            foreach (var record in cameras.Values.ToArray())
            {
                if (!record.Alive) { Remove(record); continue; }
                if (record.Target != null && (!record.Target.Alive || record.Controller == null || record.Controller.Character != record.Target.Entity.Object)) Detach(record);
            }
        }

        private void BindCamera(Record record)
        {
            var table = new Table(script);
            record.Entity.Handle.Table.Set("camera", DynValue.NewTable(table));
            void Method(string name, int min, int max, Func<CallbackArguments, DynValue> action)
            {
                Bind(table, name, min + 1, max + 1, a =>
                {
                    if (a[0].Type != DataType.Table || a[0].Table != table || !record.Alive) throw new ScriptRuntimeException("Invalid camera handle.");
                    if (!name.StartsWith("get", StringComparison.Ordinal) && !name.StartsWith("is", StringComparison.Ordinal) && name != "worldToViewport" && name != "viewportToWorld" && name != "viewportRay") NetworkAuthority.RequireScriptMutation(record.Entity);
                    return action(a);
                });
            }
            DynValue Done(Action action) { action(); return DynValue.Nil; }
            var cam = record.Camera;
            Method("activate", 0, 0, a => Done(() => { ExecutionPolicy.RequireGlobalMutation("Camera.activate"); Activate(record); }));
            Method("configureView", 1, 1, a => Done(() => ConfigureView(record, Table(a[1]))));
            Method("setStack", 1, 1, a => Done(() => { ExecutionPolicy.RequireGlobalMutation("Camera.setStack"); SetStack(record, Table(a[1])); }));
            Method("clearStack", 0, 0, a => Done(() => { ExecutionPolicy.RequireGlobalMutation("Camera.clearStack"); if (stackBase == record) ClearStack(); }));
            Method("getStack", 0, 0, a => Stack(record));
            Method("getViewport", 0, 0, a => Viewport(record));
            Method("isRendering", 0, 0, a => DynValue.NewBoolean(cam.isActiveAndEnabled));
            Method("trackEntity", 2, 2, a => Done(() => TrackEntity(record, entities.Resolve(a[1]), Table(a[2]))));
            Method("stopTracking", 0, 0, a => Done(() => trackers.Remove(record)));
            Method("getFieldOfView", 0, 0, a => DynValue.NewNumber(cam.fieldOfView));
            Method("setFieldOfView", 1, 1, a => Done(() =>
            {
                var value = Range(a[1], 1, 179);
                if (record.Controller != null) { CheckNative(record); record.DesiredFieldOfView = value; ApplyFieldOfView(record); }
                cam.fieldOfView = value;
            }));
            Method("setClipPlanes", 2, 2, a => Done(() => { var near = Range(a[1], 0.001f, 10000); var far = Range(a[2], 0.002f, 1000000); if (far <= near) throw new ArgumentException("Far plane must exceed near plane."); cam.nearClipPlane = near; cam.farClipPlane = far; }));
            Method("setOrthographic", 2, 2, a => Done(() => { if (record.Controller != null) throw new InvalidOperationException("Use the native view type projection."); var size = Range(a[2], 0.001f, 100000); cam.orthographic = Boolean(a[1]); cam.orthographicSize = size; }));
            Method("setCullingMask", 1, 1, a => Done(() => cam.cullingMask = StageNineValues.Integer(a[1], int.MinValue, int.MaxValue)));
            Method("worldToViewport", 1, 1, a => Vector(script, cam.WorldToViewportPoint(Vector(a[1]))));
            Method("viewportToWorld", 1, 1, a => Vector(script, cam.ViewportToWorldPoint(Vector(a[1]))));
            Method("viewportRay", 1, 1, a => StageNineValues.Ray(script, cam.ViewportPointToRay(Vector(a[1]))));
            Method("follow", 1, 1, a => Done(() => Follow(record, characters.Resolve(a[1]), false)));
            Method("possess", 1, 1, a => Done(() => { ExecutionPolicy.RequireGlobalMutation("Camera.possess"); Follow(record, characters.Resolve(a[1]), true); }));
            Method("detach", 0, 0, a => Done(() => { ExecutionPolicy.RequireGlobalMutation("Camera.detach"); Detach(record); }));
            Method("getTarget", 0, 0, a => record.Target?.Alive == true ? record.Target.Entity.Handle : DynValue.Nil);
            Method("getViewType", 0, 0, a => { CheckNative(record); return DynValue.NewString(ViewName(record.Controller.ActiveViewType)); });
            Method("getViewTypes", 0, 0, a => { CheckNative(record); var list = new Table(script); var i = 0; foreach (var view in record.Controller.ViewTypes) if (view != null) list.Set(++i, DynValue.NewString(ViewName(view))); return DynValue.NewTable(list); });
            Method("setViewType", 1, 2, a => Done(() => { CheckNative(record); var view = record.Controller.ViewTypes.FirstOrDefault(t => t != null && ViewName(t).Equals(String(a[1]), StringComparison.OrdinalIgnoreCase)); if (view == null) throw new ArgumentException("View is not installed on camera."); CheckPerspective(record, view.FirstPersonPerspective); record.Controller.SetViewType(view.GetType(), a.Count == 2 || Boolean(a[2])); ApplyFieldOfView(record); }));
            Method("setPerspective", 1, 2, a => Done(() => { CheckNative(record); var first = Boolean(a[1]); CheckPerspective(record, first); record.Controller.SetPerspective(first, a.Count == 2 || Boolean(a[2])); ApplyFieldOfView(record); }));
            Method("isFirstPerson", 0, 0, a => { CheckNative(record); return DynValue.NewBoolean(record.Controller.ActiveViewType.FirstPersonPerspective); });
            Method("setAnchorOffset", 1, 1, a => Done(() => { CheckNative(record); record.Controller.AnchorOffset = Vector(a[1]); }));
            Method("zoom", 1, 1, a => Done(() => { CheckNative(record); if (record.Target == null) throw new InvalidOperationException("Attach a character first."); record.Controller.TryZoom(Boolean(a[1])); }));
            Method("isZoomed", 0, 0, a => { CheckNative(record); return DynValue.NewBoolean(record.Controller.Zoom); });
            Method("addPositionalForce", 1, 1, a => Done(() => { CheckNative(record); if (record.Target == null) throw new InvalidOperationException("Attach a character first."); record.Controller.AddPositionalForce(Vector(a[1])); }));
            Method("addRotationalForce", 1, 1, a => Done(() => { CheckNative(record); if (record.Target == null) throw new InvalidOperationException("Attach a character first."); record.Controller.AddRotationalForce(Vector(a[1])); }));
        }

        private static void ApplyFieldOfView(Record record)
        {
            if (record.Target == null || !record.DesiredFieldOfView.HasValue) return;
            var view = record.Controller.ActiveViewType;
            view.FieldOfView = record.DesiredFieldOfView.Value;
            view.UpdateFieldOfView(true);
        }

        private static void CheckPerspective(Record record, bool first)
        {
            if (!record.Controller.ViewTypes.Any(v => v != null && v.FirstPersonPerspective == first) ||
                (record.Target != null && !record.Target.Locomotion.MovementTypes.Any(v => v != null && v.FirstPersonPerspective == first)))
                throw new InvalidOperationException("Perspective is not configured on camera and character.");
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            ClearLayout();
            ClearStack();
            foreach (var record in cameras.Values.ToArray()) Remove(record);
        }

        private sealed class Record
        {
            internal readonly EntityRecord Entity;
            internal readonly NativeCamera Camera;
            internal readonly CameraController Controller;
            internal readonly CameraControllerHandler Handler;
            internal CharacterService.Record Target;
            internal float? DesiredFieldOfView;
            internal readonly bool InitialRender;
            internal readonly bool InitialListener;
            internal ILookSource PriorLook;
            internal PlayerInput Input;
            internal bool LocalPossession;
            internal ResourceScope.Registration TargetRegistration;
            internal Action<ViewType, bool> ViewChanged;
            internal Action<bool> ZoomChanged;
            internal void OnViewChanged(ViewType value, bool enabled) => ViewChanged?.Invoke(value, enabled);
            internal void OnZoomChanged(bool enabled) => ZoomChanged?.Invoke(enabled);
            internal bool Alive => Entity.Alive && Camera != null;
            internal Record(EntityRecord entity, NativeCamera camera, CameraController controller, CameraControllerHandler handler)
            {
                Entity = entity; Camera = camera; Controller = controller; Handler = handler; InitialRender = camera.enabled;
                InitialListener = entity.Object.TryGetComponent<AudioListener>(out var listener) && listener.enabled;
            }
        }
        private sealed class Release : IDisposable
        {
            private Action action;
            internal Release(Action action) => this.action = action;
            public void Dispose() { var callback = action; action = null; callback?.Invoke(); }
        }
    }
}
