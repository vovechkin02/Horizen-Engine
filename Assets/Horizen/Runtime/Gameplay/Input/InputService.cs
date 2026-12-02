using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Horizen.Persistence;
using UnityEngine.InputSystem.Users;
using Horizen.Assets;
using Horizen.Characters;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using UnityEngine;
using UnityEngine.InputSystem;
using Opsive.UltimateCharacterController.Character;
using NativeEvents = Opsive.Shared.Events.EventHandler;
using Object = UnityEngine.Object;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay.Inputs
{
    /// <summary>Exposes Unity action maps, sampled action values and binding overrides without raw device injection.</summary>
    internal sealed partial class InputService : IDisposable
    {
        private readonly Script script;
        private readonly CharacterService characters;
        private readonly EntityService entities;
        private readonly AssetService assets;
        private readonly LuaScheduler scheduler;
        private readonly Func<CallbackArguments, int, ResourceScope> scope;
        private readonly List<ActionContext> contexts = new List<ActionContext>();
        private readonly Dictionary<long, ActionContext> players = new Dictionary<long, ActionContext>();
        private readonly AtomicRecordStore profiles;
        private bool disposed;
        private long nextContextId;

        internal InputService(Script script, CharacterService characters, EntityService entities, AssetService assets,
            LuaScheduler scheduler, Func<CallbackArguments, int, ResourceScope> scope, string storageRoot, string gameId)
        {
            this.script = script; this.characters = characters; this.entities = entities; this.assets = assets; this.scheduler = scheduler; this.scope = scope;
            profiles = new AtomicRecordStore(storageRoot, gameId, "input-profiles");
        }

        internal void Register()
        {
            var module = new Table(script);
            script.Globals.Set("Input", DynValue.NewTable(module));
            RegisterConstruction(module);
            Bind(module, "getDevices", 0, 0, a => Devices(InputSystem.devices));
            Bind(module, "listProfiles", 0, 0, a =>
            {
                var list = new Table(script); var index = 0;
                foreach (var name in profiles.Names()) list.Set(++index, DynValue.NewString(name));
                return DynValue.NewTable(list);
            });
            Bind(module, "deleteProfile", 1, 1, a => DynValue.NewBoolean(profiles.Delete(String(a[0]))));
            Bind(module, "load", 1, 2, a => Load(String(a[0]), scope(a, 1)));
            Bind(module, "forCharacter", 1, 1, a => Player(characters.Resolve(a[0])).Handle);
            Bind(module, "setGameplayEnabled", 2, 2, a =>
            {
                var record = characters.Resolve(a[0]); Horizen.Networking.NetworkAuthority.RequireScriptMutation(record.Entity); record.Control.Check(true);
                var context = Player(record);
                var enabled = Boolean(a[1]);
                context.CancelRebinds();
                if (enabled) context.Player.ActivateInput(); else context.Player.DeactivateInput();
                NativeEvents.ExecuteEvent<bool>(record.Entity.Object, "OnEnableGameplayInput", enabled);
                return DynValue.Nil;
            });
            Bind(module, "overrideMovement", 3, 4, a =>
            {
                var record = characters.Resolve(a[0]); Horizen.Networking.NetworkAuthority.RequireScriptMutation(record.Entity); record.Control.Check(true);
                var handler = record.Entity.Object.GetComponent<UltimateCharacterLocomotionHandler>();
                if (handler == null) throw new ArgumentException("Character has no native input handler.");
                var horizontal = Number(a[1]); var forward = Number(a[2]);
                if (Mathf.Abs(horizontal) > 1 || Mathf.Abs(forward) > 1) throw new ArgumentException("Movement input must be in [-1,1].");
                var look = Vector2.zero;
                if (a.Count == 4) { var value = Table(a[3]); look = new Vector2(Number(value.Get("x")), Number(value.Get("y"))); if (look.sqrMagnitude > 1000000) throw new ArgumentException("Look input out of range."); }
                var context = Player(record);
                context.OverrideHandler = handler;
                handler.OverriddenHorizontalMovement = horizontal;
                handler.OverriddenForwardMovement = forward;
                handler.OverriddenLookVector = look;
                handler.OverrideInput = true;
                return DynValue.Nil;
            });
            Bind(module, "clearOverride", 1, 1, a => { var record = characters.Resolve(a[0]); Horizen.Networking.NetworkAuthority.RequireScriptMutation(record.Entity); record.Control.Check(true); if (players.TryGetValue(record.Entity.Id, out var context)) context.ClearOverride(); return DynValue.Nil; });
        }

        private DynValue Devices(IEnumerable<InputDevice> devices)
        {
            var list = new Table(script); var index = 0;
            foreach (var device in devices)
            {
                var row = new Table(script);
                row.Set("id", DynValue.NewNumber(device.deviceId));
                row.Set("layout", DynValue.NewString(device.layout));
                row.Set("name", DynValue.NewString(device.displayName));
                list.Set(++index, DynValue.NewTable(row));
            }
            return DynValue.NewTable(list);
        }

        private ActionContext Player(CharacterService.Record record)
        {
            record.Control.Check(true);
            if (players.TryGetValue(record.Entity.Id, out var existing)) { if (existing.Alive) return existing; existing.Close(); }
            var player = FindPlayerInput(record.Entity.Object);
            if (player == null || player.actions == null) throw new InvalidOperationException("Character has no Unity PlayerInput action asset.");
            var child = record.Entity.Scope.CreateChild("player-input");
            try
            {
                var context = new ActionContext(this, child, player.actions, player, record);
                players[record.Entity.Id] = context;
                return context;
            }
            catch { child.Dispose(); throw; }
        }

        // The native UCC proxy can reparent input to its persistent scheduler.
        internal static PlayerInput FindPlayerInput(GameObject root)
        {
            if (root.TryGetComponent<Opsive.Shared.Input.PlayerInputProxy>(out var proxy) && proxy.PlayerInput != null &&
                proxy.PlayerInput.TryGetComponent<PlayerInput>(out var input))
                return input;
            return root.GetComponentInChildren<PlayerInput>(true);
        }

        private DynValue Load(string address, ResourceScope owner)
        {
            if (disposed) throw new ObjectDisposedException(nameof(InputService));
            var staging = owner.CreateChild("input-load");
            try
            {
                var load = assets.Load(address, "inputActions", staging);
                return scheduler.Token(scheduler.CreateOperation(staging, operation =>
                {
                    if (!load.IsDone) return;
                    if (load.Error != null) throw new InvalidOperationException(load.Error);
                    var lease = assets.Resolve(load.Result);
                    if (!(lease.Value is InputActionAsset asset)) throw new ArgumentException("Expected InputActionAsset.");
                    // Programmatically created maps and actions assign their IDs on first access.
                    foreach (var map in asset.actionMaps)
                    {
                        _ = map.id;
                        foreach (var action in map.actions) _ = action.id;
                    }
                    var clone = Object.Instantiate(asset);
                    var child = owner.CreateChild("input:" + address);
                    try
                    {
                        lease.TransferTo(child);
                        var context = new ActionContext(this, child, clone, null, null);
                        operation.Complete(context.Handle);
                    }
                    catch { child.Dispose(); EntityService.DestroyObject(clone); throw; }
                }, staging.Dispose));
            }
            catch { staging.Dispose(); throw; }
        }

        internal void BeforeRelease(CharacterService.Record record)
        {
            if (players.TryGetValue(record.Entity.Id, out var context)) { context.CancelRebinds(); context.ClearOverride(); }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (var context in contexts.ToArray()) context.Close();
            players.Clear();
        }

        private sealed partial class ActionContext : IDisposable
        {
            private readonly InputService owner;
            private readonly InputActionAsset asset;
            private readonly ResourceScope scope;
            private readonly CharacterService.Record character;
            private readonly ResourceScope.Registration registration;
            private readonly string eventPrefix;
            private readonly HashSet<InputAction> observed = new HashSet<InputAction>();
            private readonly Dictionary<InputAction, LuaOperation> rebinds = new Dictionary<InputAction, LuaOperation>();
            internal readonly PlayerInput Player;
            private InputUser standaloneUser;
            internal UltimateCharacterLocomotionHandler OverrideHandler;
            internal DynValue Handle;
            private bool disposed;
            internal bool Alive => !disposed && !scope.IsDisposed && asset != null && (character == null || (character.Alive && Player != null && Player.actions == asset));

            internal ActionContext(InputService owner, ResourceScope scope, InputActionAsset asset, PlayerInput player, CharacterService.Record character)
            {
                if (owner.contexts.Count >= 128) throw new InvalidOperationException("Input context capacity exceeded.");
                this.owner = owner; this.scope = scope; this.asset = asset; Player = player; this.character = character;
                eventPrefix = "input:" + (++owner.nextContextId) + ":";
                registration = scope.Track(this);
                owner.contexts.Add(this);
                try { Register(); }
                catch { Dispose(); throw; }
            }

            private InputAction Action(string name) => asset.FindAction(name, false) ?? throw new ArgumentException("Unknown input action: " + name);
            private InputActionMap Map(string name) => asset.FindActionMap(name, false) ?? throw new ArgumentException("Unknown input map: " + name);
            private void Check()
            {
                if (!Alive) throw new ScriptRuntimeException("Input context is no longer alive.");
                if (character != null) { Horizen.Networking.NetworkAuthority.RequireScriptMutation(character.Entity); character.Control.Check(true); }
            }
            private static void CheckBinding(InputAction action, int index)
            {
                if (action.bindings[index].isComposite) throw new ArgumentException("Rebind individual composite parts, not the composite root.");
            }
            private static int BindingIndex(InputAction action, DynValue value) => StageNineValues.Integer(value, 0, action.bindings.Count - 1);
            private void Idle(InputAction action)
            {
                if (rebinds.ContainsKey(action)) throw new InvalidOperationException("An interactive rebind is already pending for this action.");
            }
            private void Register()
            {
                var script = owner.script;
                var table = new Table(script);
                Handle = DynValue.NewTable(table);
                RegisterDeviceAssignment(table);
                void Method(string name, int min, int max, Func<CallbackArguments, DynValue> callback)
                {
                    Bind(table, name, min + 1, max + 1, a =>
                    {
                        if (a[0].Type != DataType.Table || a[0].Table != table) throw new ScriptRuntimeException("Invalid input receiver.");
                        Check();
                        if (!name.StartsWith("get", StringComparison.Ordinal) && !name.StartsWith("is", StringComparison.Ordinal) && !name.StartsWith("was", StringComparison.Ordinal) && name != "read" && name != "exportBindings" && name != "exportProfileData" && name != "onAction" && name != "off")
                            ExecutionPolicy.RequireMutation(scope);
                        if (name == "saveProfile" || name == "createUser" || name == "pairDevice" || name == "unpairDevice")
                            ExecutionPolicy.RequireGlobalMutation("Input." + name);
                        return callback(a);
                    });
                }
                DynValue Done(System.Action callback) { callback(); return DynValue.Nil; }
                Bind(table, "isAlive", 1, 1, a => DynValue.NewBoolean(a[0].Type == DataType.Table && a[0].Table == table && Alive));
                Method("close", 0, 0, a => Done(scope.CloseFromScript));
                Method("getMaps", 0, 0, a => { var list = new Table(script); var i = 0; foreach (var map in asset.actionMaps) list.Set(++i, DynValue.NewString(map.name)); return DynValue.NewTable(list); });
                Method("getActions", 1, 1, a => { var list = new Table(script); var i = 0; foreach (var action in Map(String(a[1])).actions) list.Set(++i, DynValue.NewString(action.name)); return DynValue.NewTable(list); });
                Method("enableMap", 1, 1, a => Done(() => { CheckNoRebind(); Map(String(a[1])).Enable(); }));
                Method("disableMap", 1, 1, a => Done(() => { CheckNoRebind(); Map(String(a[1])).Disable(); }));
                Method("switchMap", 1, 1, a => Done(() => { CheckNoRebind(); var map = Map(String(a[1])); if (Player != null) Player.SwitchCurrentActionMap(map.name); else { asset.Disable(); map.Enable(); } }));
                Method("isPressed", 1, 1, a => DynValue.NewBoolean(Action(String(a[1])).IsPressed()));
                Method("wasPressed", 1, 1, a => DynValue.NewBoolean(Action(String(a[1])).WasPressedThisFrame()));
                Method("wasReleased", 1, 1, a => DynValue.NewBoolean(Action(String(a[1])).WasReleasedThisFrame()));
                Method("wasPerformed", 1, 1, a => DynValue.NewBoolean(Action(String(a[1])).WasPerformedThisFrame()));
                Method("read", 1, 1, a => Read(Action(String(a[1]))));
                Method("onAction", 2, 3, a =>
                {
                    var action = Action(String(a[1]));
                    var caller = owner.scope(a, 3);
                    if (observed.Add(action)) { action.started += OnAction; action.performed += OnAction; action.canceled += OnAction; }
                    return owner.entities.Events.Subscribe(eventPrefix + action.id, a[2], caller, targetScope: scope);
                });
                Method("off", 1, 1, a => DynValue.NewBoolean(owner.entities.Events.Unsubscribe(a[1])));
                Method("getBindings", 1, 1, a =>
                {
                    var action = Action(String(a[1])); var list = new Table(script);
                    for (var i = 0; i < action.bindings.Count; i++)
                    {
                        var binding = action.bindings[i]; var entry = new Table(script);
                        entry.Set("index", DynValue.NewNumber(i)); entry.Set("path", DynValue.NewString(binding.path ?? ""));
                        entry.Set("effectivePath", DynValue.NewString(binding.effectivePath ?? "")); entry.Set("display", DynValue.NewString(action.GetBindingDisplayString(i)));
                        entry.Set("isComposite", DynValue.NewBoolean(binding.isComposite)); entry.Set("isPartOfComposite", DynValue.NewBoolean(binding.isPartOfComposite));
                        list.Set(i + 1, DynValue.NewTable(entry));
                    }
                    return DynValue.NewTable(list);
                });
                Method("setBinding", 3, 3, a => Done(() => { var action = Action(String(a[1])); Idle(action); var index = BindingIndex(action, a[2]); CheckBinding(action, index); action.ApplyBindingOverride(index, String(a[3])); }));
                Method("resetBinding", 2, 2, a => Done(() => { var action = Action(String(a[1])); Idle(action); action.RemoveBindingOverride(BindingIndex(action, a[2])); }));
                Method("resetBindings", 0, 0, a => Done(() => { if (rebinds.Count != 0) throw new InvalidOperationException("Rebinding in progress."); asset.RemoveAllBindingOverrides(); }));
                Method("exportBindings", 0, 0, a => DynValue.NewString(asset.SaveBindingOverridesAsJson()));
                Method("importBindings", 1, 1, a => Done(() =>
                {
                    if (rebinds.Count != 0 || a[1].Type != DataType.String || a[1].String.Length > 1000000) throw new ArgumentException("Invalid override JSON or rebinding in progress.");
                    var previous = asset.SaveBindingOverridesAsJson();
                    try { asset.LoadBindingOverridesFromJson(a[1].String, true); }
                    catch { asset.LoadBindingOverridesFromJson(previous, true); throw; }
                }));
                Method("exportProfileData", 0, 0, a => ExportProfile());
                Method("importProfileData", 1, 1, a => Done(() => ImportProfile(Table(a[1]))));
                Method("saveProfile", 1, 1, a => Done(() => SaveProfile(String(a[1]))));
                Method("loadProfile", 1, 1, a => Done(() => LoadProfile(String(a[1]))));
                Method("getDevices", 0, 0, a => owner.Devices(Player != null ? (IEnumerable<InputDevice>)Player.devices : standaloneUser.valid ? (IEnumerable<InputDevice>)standaloneUser.pairedDevices : InputSystem.devices));
                Method("createUser", 0, 0, a => Done(CreateUser));
                Method("pairDevice", 1, 1, a => Done(() => PairDevice(StageNineValues.Integer(a[1], 1, int.MaxValue))));
                Method("unpairDevice", 1, 1, a => Done(() => UnpairDevice(StageNineValues.Integer(a[1], 1, int.MaxValue))));
                Method("addComposite", 3, 3, a => Done(() => AddComposite(String(a[1]), String(a[2]), Table(a[3]))));
                Method("rebind", 2, 3, a => Rebind(Action(String(a[1])), a[2], a.Count == 4 ? StageNineValues.Positive(a[3], 120) : 15));
            }

            /// <summary>Profiles match the exact action and binding GUID layout, not only asset names.</summary>
            private string Fingerprint()
            {
                var text = new StringBuilder();
                foreach (var map in asset.actionMaps)
                {
                    text.Append(map.id);
                    foreach (var action in map.actions)
                    {
                        text.Append(action.id);
                        foreach (var binding in action.bindings) text.Append(binding.id).Append(binding.path).Append('|');
                    }
                }
                using var sha = SHA256.Create();
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString())));
            }

            private DynValue ExportProfile()
            {
                CheckNoRebind();
                var record = new Table(owner.script);
                record.Set("schema", DynValue.NewNumber(1));
                record.Set("layout", DynValue.NewString(Fingerprint()));
                record.Set("overrides", DynValue.NewString(asset.SaveBindingOverridesAsJson()));
                return DynValue.NewTable(record);
            }

            private void SaveProfile(string name) => owner.profiles.Write(name, LuaDataCodec.Encode(ExportProfile()));

            private void LoadProfile(string name) => ImportProfile(Table(LuaDataCodec.Decode(owner.script, owner.profiles.Read(name))));

            private void ImportProfile(Table record)
            {
                CheckNoRebind();
                if (record.MetaTable != null || record.Get("schema").Type != DataType.Number || record.Get("layout").Type != DataType.String)
                    throw new ArgumentException("Invalid input profile data.");
                if (record.Get("schema").Number != 1 || record.Get("layout").String != Fingerprint() || record.Get("overrides").Type != DataType.String || record.Get("overrides").String.Length > 65536)
                    throw new InvalidOperationException("Input profile does not match this action layout.");
                var previous = asset.SaveBindingOverridesAsJson();
                try { asset.LoadBindingOverridesFromJson(record.Get("overrides").String, true); }
                catch { asset.LoadBindingOverridesFromJson(previous, true); throw; }
            }

            private void CreateUser()
            {
                CheckNoRebind();
                if (Player != null || standaloneUser.valid || asset.actionMaps.Any(map => map.enabled)) throw new InvalidOperationException("Expected an unpaired disabled standalone action context.");
                standaloneUser = InputUser.CreateUserWithoutPairedDevices();
                try { standaloneUser.AssociateActionsWithUser(asset); }
                catch { standaloneUser.UnpairDevicesAndRemoveUser(); standaloneUser = default; throw; }
            }

            private InputUser CheckPairing()
            {
                CheckNoRebind();
                var user = Player != null ? Player.user : standaloneUser;
                if (!user.valid || (Player != null && !Player.isActiveAndEnabled))
                    throw new InvalidOperationException("An active local PlayerInput or standalone input user is required.");
                return user;
            }

            private void PairDevice(int id)
            {
                var current = CheckPairing();
                var device = InputSystem.GetDeviceById(id) ?? throw new ArgumentException("Unknown device.");
                foreach (var user in InputUser.all)
                    if (user.id != current.id && user.pairedDevices.Contains(device))
                        throw new InvalidOperationException("Device belongs to another input user.");
                if (!current.pairedDevices.Contains(device)) InputUser.PerformPairingWithDevice(device, current);
            }

            private void UnpairDevice(int id)
            {
                var current = CheckPairing();
                var device = InputSystem.GetDeviceById(id) ?? throw new ArgumentException("Unknown device.");
                if (!current.pairedDevices.Contains(device)) throw new InvalidOperationException("Device is not paired to this player.");
                current.UnpairDevice(device);
            }

            private void AddComposite(string actionName, string kind, Table parts)
            {
                CheckNoRebind();
                if (Player != null || standaloneUser.valid || asset.actionMaps.Any(map => map.enabled)) throw new InvalidOperationException("Composite construction requires an entirely disabled standalone action asset.");
                var action = Action(actionName);
                var expected = kind switch
                {
                    "1DAxis" => new[] { "negative", "positive" },
                    "2DVector" => new[] { "up", "down", "left", "right" },
                    "3DVector" => new[] { "up", "down", "left", "right", "forward", "backward" },
                    _ => throw new ArgumentException("Unsupported composite type.")
                };
                if (parts.MetaTable != null || parts.Pairs.Count() != expected.Length || action.bindings.Count + expected.Length + 1 > 256)
                    throw new ArgumentException("Invalid composite parts or binding capacity.");
                var paths = expected.Select(name => String(parts.Get(name))).ToArray();
                var composite = action.AddCompositeBinding(kind);
                for (var i = 0; i < expected.Length; i++) composite = composite.With(expected[i], paths[i]);
            }

            private void CheckNoRebind()
            {
                if (rebinds.Count != 0) throw new InvalidOperationException("Finish or cancel interactive rebinding first.");
            }

            private void OnAction(InputAction.CallbackContext context)
            {
                if (!Alive) return;
                try
                {
                    var table = new Table(owner.script);
                    table.Set("action", DynValue.NewString(context.action.name));
                    table.Set("map", DynValue.NewString(context.action.actionMap?.name ?? ""));
                    table.Set("phase", DynValue.NewString(context.phase.ToString()));
                    table.Set("value", ConvertValue(context.ReadValueAsObject()));
                    owner.entities.Events.Emit(eventPrefix + context.action.id, DynValue.NewTable(table));
                }
                catch (Exception exception) { Debug.LogWarning("Horizen input event: " + exception.Message); }
            }

            private DynValue Read(InputAction action) => ConvertValue(action.ReadValueAsObject());
            private DynValue ConvertValue(object value)
            {
                if (value == null) return DynValue.Nil;
                if (value is float number) return DynValue.NewNumber(number);
                if (value is bool boolean) return DynValue.NewBoolean(boolean);
                if (value is Vector3 vector) return Vector(owner.script, vector);
                if (value is Quaternion rotation) return Rotation(owner.script, rotation);
                if (value is Vector2 pair)
                {
                    var table = new Table(owner.script); table.Set("x", DynValue.NewNumber(pair.x)); table.Set("y", DynValue.NewNumber(pair.y)); return DynValue.NewTable(table);
                }
                throw new ArgumentException("Unsupported action value type.");
            }

            private DynValue Rebind(InputAction action, DynValue binding, float seconds)
            {
                if (!Application.isPlaying) throw new InvalidOperationException("Interactive rebind requires Play Mode.");
                Idle(action);
                var index = BindingIndex(action, binding); CheckBinding(action, index);
                var enabled = action.enabled;
                var previous = action.bindings[index].overridePath;
                var done = false; var cancelled = false; var started = false; var committed = false;
                InputActionRebindingExtensions.RebindingOperation native = null;
                var deadline = owner.scheduler.RealTime + seconds;
                var operation = owner.scheduler.CreateOperation(scope, result =>
                {
                    Check();
                    if (!started)
                    {
                        started = true; action.Disable();
                        native = action.PerformInteractiveRebinding(index).WithCancelingThrough("<Keyboard>/escape")
                            .OnComplete(_ => done = true).OnCancel(_ => cancelled = true);
                        native.Start();
                    }
                    if (cancelled || owner.scheduler.RealTime >= deadline && !done) throw new OperationCanceledException("Rebinding cancelled or timed out.");
                    if (done) { committed = true; result.Complete(DynValue.NewString(action.bindings[index].effectivePath ?? "")); }
                }, () =>
                {
                    rebinds.Remove(action);
                    try
                    {
                        if (native != null) { if (!done && !cancelled) native.Cancel(); native.Dispose(); }
                        if (started && !committed && asset != null)
                        {
                            if (previous == null) action.RemoveBindingOverride(index); else action.ApplyBindingOverride(index, previous);
                        }
                    }
                    finally { if (started && enabled && asset != null && (Alive || (character?.Alive == true && Player != null && Player.actions == asset))) action.Enable(); }
                });
                rebinds.Add(action, operation);
                return owner.scheduler.Token(operation);
            }

            internal void CancelRebinds()
            {
                foreach (var operation in new List<LuaOperation>(rebinds.Values)) operation.Dispose();
            }

            internal void ClearOverride()
            {
                if (OverrideHandler != null)
                {
                    OverrideHandler.OverrideInput = false;
                    OverrideHandler.OverriddenHorizontalMovement = 0;
                    OverrideHandler.OverriddenForwardMovement = 0;
                    OverrideHandler.OverriddenLookVector = Vector2.zero;
                    OverrideHandler = null;
                }
            }

            internal void Close() => scope.Dispose();

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                registration.Dispose();
                foreach (var operation in new List<LuaOperation>(rebinds.Values)) operation.Dispose();
                foreach (var action in observed) { action.started -= OnAction; action.performed -= OnAction; action.canceled -= OnAction; }
                observed.Clear();
                StopDeviceObservation();
                ClearOverride();
                if (Player != null && originalAutoSwitch.HasValue) Player.neverAutoSwitchControlSchemes = originalAutoSwitch.Value;
                if (standaloneUser.valid) standaloneUser.UnpairDevicesAndRemoveUser();
                if (character == null && asset != null) { asset.Disable(); EntityService.DestroyObject(asset); }
                owner.contexts.Remove(this);
                if (character != null && owner.players.TryGetValue(character.Entity.Id, out var value) && value == this) owner.players.Remove(character.Entity.Id);
            }
        }
    }
}
