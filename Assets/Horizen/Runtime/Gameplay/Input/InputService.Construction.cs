using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Entities;
using Horizen.Characters;
using Horizen.Networking;
using Horizen.Scripting.Scheduling;
using Horizen.Lifetimes;
using Horizen.Presentation;
using MoonSharp.Interpreter;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Users;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay.Inputs
{
    internal sealed partial class InputService
    {
        private void RegisterConstruction(Table module)
        {
            Bind(module, "create", 1, 2, a => CreateContext(Table(a[0]), scope(a, 1)));
            Bind(module, "joinLocal", 1, 2, a => JoinLocal(Table(a[0]), scope(a, 1)));
            script.DoString(@"local input = Input
                function input.forwardControl(context, mapping, look)
                    if not Network.Control.getLocalStatus().assigned then return false end
                    local value = context:read(mapping.move)
                    local x, y = 0, 0
                    if value ~= nil then
                        assert(type(value) == 'table' and type(value.x) == 'number' and type(value.y) == 'number', 'Movement action must return Vector2')
                        x, y = math.max(-1, math.min(1, value.x)), math.max(-1, math.min(1, value.y))
                    end
                    local packet = {horizontal=x, forward=y, look=look}
                    if mapping.aim then packet.aim = context:isPressed(mapping.aim) end
                    if mapping.use then
                        packet.use = {slot=mapping.slot, action=mapping.action, active=context:isPressed(mapping.use)}
                    end
                    return Network.Control.input(packet)
                end", null, "Horizen/input-control-forwarder");
            Horizen.Development.ApiContracts.Record(module, "forwardControl", 2, 3, false);
        }

        private static Table Array(DynValue value, int minimum, int maximum)
        {
            var table = Table(value);
            if (table.MetaTable != null || table.Length < minimum || table.Length > maximum || table.Pairs.Count() != table.Length)
                throw new ArgumentException("Expected a bounded dense array.");
            return table;
        }

        private static string Name(DynValue value)
        {
            var text = String(value);
            if (string.IsNullOrWhiteSpace(text) || text.Length > 64 || text.Contains("/")) throw new ArgumentException("Invalid input name.");
            return text;
        }

        /// <summary>Builds an independent native action asset; malformed layouts never publish a context.</summary>
        private DynValue CreateContext(Table options, ResourceScope owner)
        {
            PresentationResources.Keys(options, "maps", "schemes");
            var maps = Array(options.Get("maps"), 1, 16);
            var lifetime = owner.CreateChild("runtime-input");
            var asset = ScriptableObject.CreateInstance<InputActionAsset>();
            try
            {
                var mapNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var i = 1; i <= maps.Length; i++)
                {
                    var row = Table(maps.Get(i));
                    PresentationResources.Keys(row, "name", "actions");
                    var name = Name(row.Get("name"));
                    if (!mapNames.Add(name)) throw new ArgumentException("Duplicate input map name.");
                    var map = new InputActionMap(name);
                    var actions = Array(row.Get("actions"), 1, 64);
                    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (var j = 1; j <= actions.Length; j++)
                    {
                        var spec = Table(actions.Get(j));
                        PresentationResources.Keys(spec, "name", "type", "bindings", "expectedControlType");
                        var actionName = Name(spec.Get("name"));
                        if (!names.Add(actionName)) throw new ArgumentException("Duplicate input action name.");
                        var typeName = String(spec.Get("type"));
                        if (typeName != "Button" && typeName != "Value" && typeName != "PassThrough") throw new ArgumentException("Unknown action type.");
                        var expected = spec.Get("expectedControlType").IsNil() ? null : Name(spec.Get("expectedControlType"));
                        var action = map.AddAction(actionName, (InputActionType)Enum.Parse(typeof(InputActionType), typeName), expectedControlLayout: expected);
                        var bindings = Array(spec.Get("bindings"), 0, 32);
                        for (var k = 1; k <= bindings.Length; k++)
                        {
                            AddRuntimeBinding(action, bindings.Get(k));
                        }
                    }
                    asset.AddActionMap(map);
                }
                if (!options.Get("schemes").IsNil()) AddRuntimeSchemes(asset, Array(options.Get("schemes"), 1, 16));
                return new ActionContext(this, lifetime, asset, null, null).Handle;
            }
            catch
            {
                lifetime.Dispose();
                EntityService.DestroyObject(asset);
                throw;
            }
        }

        /// <summary>Builds direct bindings with native binding groups and bounded built-in modifier strings.</summary>
        private static void AddRuntimeBinding(InputAction action, DynValue value)
        {
            if (value.Type == DataType.String)
            {
                var path = PresentationResources.Text(value, 256);
                if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Empty binding path.");
                action.AddBinding(path);
                return;
            }
            var row = Table(value);
            PresentationResources.Keys(row, "path", "groups", "processors", "interactions");
            var binding = PresentationResources.Text(row.Get("path"), 256);
            if (string.IsNullOrWhiteSpace(binding)) throw new ArgumentException("Empty binding path.");
            string OptionalText(string key) => row.Get(key).IsNil() ? null : PresentationResources.Text(row.Get(key), 256);
            action.AddBinding(binding, interactions: OptionalText("interactions"), processors: OptionalText("processors"), groups: OptionalText("groups"));
        }

        /// <summary>Authors native control schemes with required and optional device paths.</summary>
        private static void AddRuntimeSchemes(InputActionAsset asset, Table rows)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var groups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 1; i <= rows.Length; i++)
            {
                var row = Table(rows.Get(i));
                PresentationResources.Keys(row, "name", "group", "devices");
                var name = Name(row.Get("name"));
                var group = row.Get("group").IsNil() ? name : Name(row.Get("group"));
                if (group.Contains(";") || !names.Add(name) || !groups.Add(group)) throw new ArgumentException("Duplicate scheme or binding group.");
                var devices = Array(row.Get("devices"), 1, 8);
                var requirements = new List<InputControlScheme.DeviceRequirement>();
                var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var j = 1; j <= devices.Length; j++)
                {
                    var device = Table(devices.Get(j)); PresentationResources.Keys(device, "path", "optional");
                    var path = PresentationResources.Text(device.Get("path"), 128);
                    if (!path.StartsWith("<", StringComparison.Ordinal) || !path.EndsWith(">", StringComparison.Ordinal) || !paths.Add(path)) throw new ArgumentException("Expected unique device layout paths.");
                    requirements.Add(new InputControlScheme.DeviceRequirement { controlPath = path, isOptional = !device.Get("optional").IsNil() && Boolean(device.Get("optional")) });
                }
                if (requirements.All(requirement => requirement.isOptional)) throw new ArgumentException("A control scheme needs a required device.");
                asset.AddControlScheme(new InputControlScheme(name, requirements, group));
            }
        }

        /// <summary>Constructs an active local player and commits discovery only after explicit device assignment.</summary>
        private DynValue JoinLocal(Table options, ResourceScope owner)
        {
            ExecutionPolicy.RequireGlobalMutation("Input.joinLocal");
            if (!Application.isPlaying || NetworkAuthority.SessionActive) throw new InvalidOperationException("Local player construction requires offline Play Mode.");
            PresentationResources.Keys(options, "definition", "devices", "scheme");
            var definition = CharacterBindings.Parse(Table(options.Get("definition")));
            if (definition.controller != "player" || !definition.active) throw new ArgumentException("Expected an active player definition.");
            var list = Array(options.Get("devices"), 1, 8);
            var ids = new HashSet<int>(); var copy = new Table(script);
            for (var i = 1; i <= list.Length; i++)
            {
                var id = StageNineValues.Integer(list.Get(i), 1, int.MaxValue);
                var device = InputSystem.GetDeviceById(id) ?? throw new ArgumentException("Unknown device.");
                if (!ids.Add(id) || InputUser.all.Any(user => user.pairedDevices.Contains(device))) throw new InvalidOperationException("Requested device is already assigned or duplicated.");
                copy.Set(i, DynValue.NewNumber(id));
            }
            var scheme = options.Get("scheme").IsNil() ? null : String(options.Get("scheme"));
            var creation = characters.Create(definition, null, owner, false);
            CharacterService.Record record = null;
            var committed = false;
            var deadline = scheduler.RealTime + 45;
            try
            {
                return scheduler.Token(scheduler.CreateOperation(owner, operation =>
                {
                    if (NetworkAuthority.SessionActive || scheduler.RealTime >= deadline) throw new InvalidOperationException("Local player construction expired or networking started.");
                    if (!creation.IsDone) return;
                    if (creation.Error != null) throw new InvalidOperationException(creation.Error);
                    record ??= characters.Resolve(creation.Result);
                    if (!record.Control.MutationReady) return;
                    var context = Player(record);
                    context.AssignDevices(copy, scheme);
                    operation.RequireCommit();
                    record.PendingRecipe = false;
                    record.Entity.PendingPublication = false;
                    entities.Events.Emit("global:character.created", record.Entity.Handle);
                    committed = true;
                    operation.Complete(record.Entity.Handle);
                }, Cleanup));
            }
            catch { Cleanup(); throw; }

            void Cleanup()
            {
                if (!creation.IsDone) creation.Dispose();
                if (committed) return;
                if (record == null && creation.IsDone && creation.Error == null && !creation.Result.IsNil())
                {
                    try { record = characters.Resolve(creation.Result, false); }
                    catch (ScriptRuntimeException) { return; }
                }
                if (record != null && record.Entity.Alive) entities.RequestDestroy(record.Entity);
            }
        }

        private sealed partial class ActionContext
        {
            private bool? originalAutoSwitch;
            private bool observingDevices;

            /// <summary>Queues native device lifecycle notifications rather than invoking Lua inside Input System callbacks.</summary>
            private void OnDeviceChange(InputUser user, InputUserChange change, InputDevice device)
            {
                if (!Alive) return;
                var assigned = Player == null ? standaloneUser : Player.user;
                if (!assigned.valid || assigned.id != user.id) return;
                try
                {
                    var payload = new Table(owner.script);
                    payload.Set("change", DynValue.NewString(change.ToString()));
                    if (device != null)
                    {
                        payload.Set("device", DynValue.NewNumber(device.deviceId));
                        payload.Set("layout", DynValue.NewString(device.layout));
                    }
                    owner.entities.Events.Emit(eventPrefix + "device", DynValue.NewTable(payload));
                }
                catch (Exception error) { Debug.LogWarning("Horizen input device event: " + error.Message); }
            }

            private void StopDeviceObservation()
            {
                if (!observingDevices) return;
                InputUser.onChange -= OnDeviceChange;
                observingDevices = false;
            }

            /// <summary>Replaces device assignment atomically for a standalone user or an initialized native PlayerInput.</summary>
            internal void AssignDevices(Table list, string scheme)
            {
                ExecutionPolicy.RequireGlobalMutation("Input.assignDevices");
                CheckNoRebind();
                var current = CheckPairing();
                if (list.MetaTable != null || list.Length < 1 || list.Length > 8 || list.Pairs.Count() != list.Length)
                    throw new ArgumentException("Expected one to eight device IDs.");
                var next = new List<InputDevice>();
                for (var i = 1; i <= list.Length; i++)
                {
                    var id = StageNineValues.Integer(list.Get(i), 1, int.MaxValue);
                    var device = InputSystem.GetDeviceById(id) ?? throw new ArgumentException("Unknown device.");
                    if (next.Contains(device)) throw new ArgumentException("Duplicate device.");
                    foreach (var other in InputUser.all)
                        if (other.id != current.id && (other.pairedDevices.Contains(device) || other.lostDevices.Contains(device))) throw new InvalidOperationException("Device is already paired to another user.");
                    next.Add(device);
                }
                if (scheme != null && !asset.controlSchemes.Any(value => value.name == scheme))
                    throw new ArgumentException("Unknown native PlayerInput control scheme.");
                if (scheme == null) scheme = current.controlScheme?.name;
                if (scheme != null)
                {
                    var selected = asset.controlSchemes.First(value => value.name == scheme);
                    using var match = selected.PickDevicesFrom(next.ToArray());
                    if (!match.isSuccessfulMatch || match.devices.Count != next.Count || next.Any(device => !match.devices.Contains(device))) throw new InvalidOperationException("The supplied device set does not match the control scheme.");
                }
                var previous = current.pairedDevices.ToArray();
                var previousScheme = current.controlScheme?.name;
                var autoSwitch = Player != null && Player.neverAutoSwitchControlSchemes;
                try
                {
                    if (Player != null) Player.neverAutoSwitchControlSchemes = true;
                    ReplaceDevices(current, next.ToArray(), scheme);
                    if (Player != null && !originalAutoSwitch.HasValue) originalAutoSwitch = autoSwitch;
                }
                catch (Exception error)
                {
                    try { ReplaceDevices(CheckPairing(), previous, previousScheme); }
                    catch (Exception rollback) { throw new AggregateException("Device assignment rollback failed.", error, rollback); }
                    finally { if (Player != null) Player.neverAutoSwitchControlSchemes = autoSwitch; }
                    throw;
                }
            }

            private void ReplaceDevices(InputUser user, InputDevice[] devices, string scheme)
            {
                if (Player != null && !string.IsNullOrEmpty(scheme))
                {
                    Player.SwitchCurrentControlScheme(scheme, devices);
                    if (Player.currentControlScheme != scheme || Player.user.hasMissingRequiredDevices || Player.devices.Count != devices.Length || devices.Any(device => !Player.devices.Contains(device)))
                        throw new InvalidOperationException("The selected devices do not satisfy the control scheme.");
                    return;
                }
                foreach (var device in user.pairedDevices.ToArray()) user.UnpairDevice(device);
                foreach (var device in devices) InputUser.PerformPairingWithDevice(device, user);
                if (Player == null)
                {
                    if (scheme != null || user.controlScheme.HasValue) user.ActivateControlScheme(scheme);
                    if (user.hasMissingRequiredDevices) throw new InvalidOperationException("The selected devices do not satisfy the control scheme.");
                }
            }

            private void RegisterDeviceAssignment(Table table)
            {
                Bind(table, "assignDevices", 2, 3, a =>
                {
                    if (a[0].Type != DataType.Table || a[0].Table != table) throw new ScriptRuntimeException("Invalid input receiver.");
                    Check(); ExecutionPolicy.RequireMutation(scope);
                    AssignDevices(Table(a[1]), a.Count == 3 ? String(a[2]) : null);
                    return DynValue.Nil;
                });
                Bind(table, "onDeviceChange", 2, 3, a =>
                {
                    if (a[0].Type != DataType.Table || a[0].Table != table) throw new ScriptRuntimeException("Invalid input receiver.");
                    Check();
                    var token = owner.entities.Events.Subscribe(eventPrefix + "device", a[1], owner.scope(a, 2), targetScope: scope);
                    if (!observingDevices) { InputUser.onChange += OnDeviceChange; observingDevices = true; }
                    return token;
                });
                Bind(table, "getControlSchemes", 1, 1, a =>
                {
                    if (a[0].Type != DataType.Table || a[0].Table != table) throw new ScriptRuntimeException("Invalid input receiver.");
                    Check(); var list = new Table(owner.script); var index = 0;
                    foreach (var scheme in asset.controlSchemes)
                    {
                        var row = new Table(owner.script);
                        row.Set("name", DynValue.NewString(scheme.name)); row.Set("group", DynValue.NewString(scheme.bindingGroup));
                        list.Set(++index, DynValue.NewTable(row));
                    }
                    return DynValue.NewTable(list);
                });
                Bind(table, "getDeviceStatus", 1, 1, a =>
                {
                    if (a[0].Type != DataType.Table || a[0].Table != table) throw new ScriptRuntimeException("Invalid input receiver.");
                    Check(); var user = Player == null ? standaloneUser : Player.user;
                    var status = new Table(owner.script);
                    status.Set("paired", DynValue.NewNumber(user.valid ? user.pairedDevices.Count : 0));
                    status.Set("lost", DynValue.NewNumber(user.valid ? user.lostDevices.Count : 0));
                    status.Set("missingRequired", DynValue.NewBoolean(user.valid && user.hasMissingRequiredDevices));
                    return DynValue.NewTable(status);
                });
                Bind(table, "getControlScheme", 1, 1, a =>
                {
                    if (a[0].Type != DataType.Table || a[0].Table != table) throw new ScriptRuntimeException("Invalid input receiver.");
                    Check();
                    var user = Player == null ? standaloneUser : Player.user;
                    var name = user.valid ? user.controlScheme?.name : null;
                    return string.IsNullOrEmpty(name) ? DynValue.Nil : DynValue.NewString(name);
                });
            }
        }
    }
}
