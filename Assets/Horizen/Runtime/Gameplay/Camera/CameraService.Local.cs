using System;
using System.Linq;
using Horizen.Lifetimes;
using Horizen.Networking;
using UnityEngine;
using MoonSharp.Interpreter;
using UnityEngine.InputSystem;
using static Horizen.Entities.LuaValues;

namespace Horizen.Gameplay.Cameras
{
    internal sealed partial class CameraService
    {
        private void PollLocalPossessions()
        {
            if (layout.Count == 0) return;
            var used = new System.Collections.Generic.HashSet<InputDevice>();
            foreach (var entry in layout.ToArray())
            {
                var camera = entry.Camera; var player = camera.Input;
                if (player == null) continue;
                if (camera.LocalPossession && (NetworkAuthority.SessionActive || !player.user.valid || player.devices.Count == 0 || player.user.hasMissingRequiredDevices || !player.neverAutoSwitchControlSchemes || player.devices.Any(device => used.Contains(device))))
                {
                    Detach(camera);
                    continue;
                }
                foreach (var device in player.devices) used.Add(device);
            }
        }

        /// <summary>Exposes opt-in native possession for independent players in an existing layout.</summary>
        private void RegisterLocalPossession(Table module)
        {
            Bind(module, "possessLocal", 2, 2, a =>
            {
                ExecutionPolicy.RequireGlobalMutation("Camera.possessLocal");
                if (NetworkAuthority.SessionActive) throw new InvalidOperationException("Local possession requires offline mode.");
                var camera = Resolve(a[0]);
                var target = characters.Resolve(a[1]);
                var player = Horizen.Gameplay.Inputs.InputService.FindPlayerInput(target.Entity.Object);
                if (!layout.Any(entry => entry.Camera == camera) || !camera.Entity.Owned || !target.Entity.Owned || player == null || !player.user.valid || player.devices.Count == 0 || player.user.hasMissingRequiredDevices || !player.neverAutoSwitchControlSchemes)
                    throw new InvalidOperationException("Expected layout camera and independently assigned player devices; disable automatic scheme switching using assignDevices.");
                if (cameras.Values.Any(other => other != camera && other.Input != null && (other.Target == target || other.Input.devices.Any(device => player.devices.Contains(device)))))
                    throw new InvalidOperationException("Local players must have distinct characters and devices.");
                Follow(camera, target, true, true);
                return DynValue.True;
            });
            Bind(module, "releaseLocal", 1, 1, a =>
            {
                ExecutionPolicy.RequireGlobalMutation("Camera.releaseLocal");
                var camera = Resolve(a[0]);
                if (camera.Input != null) Detach(camera);
                return DynValue.Nil;
            });
            Bind(module, "getPossessions", 0, 0, a =>
            {
                var result = new Table(script); var index = 0;
                foreach (var camera in cameras.Values.OrderBy(value => value.Entity.Id))
                {
                    if (!camera.Alive || camera.Input == null || camera.Target?.Alive != true) continue;
                    var row = new Table(script);
                    row.Set("camera", camera.Entity.Handle); row.Set("character", camera.Target.Entity.Handle);
                    result.Set(++index, DynValue.NewTable(row));
                }
                return DynValue.NewTable(result);
            });
        }
    }
}
