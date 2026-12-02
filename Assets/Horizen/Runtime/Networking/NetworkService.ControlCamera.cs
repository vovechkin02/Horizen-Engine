using System;
using Horizen.Entities;
using Horizen.Networking.Characters;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Camera;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        private EntityRecord controlCamera;
        private Vector3 controlCameraOffset;

        /// <summary>Optional local presentation camera. Never attaches a client look source to a remote UCC object.</summary>
        private void RegisterControlCamera(Table module)
        {
            Bind(module, "attachCamera", 2, 2, a =>
            {
                RequireWire(Unity.Netcode.NetworkManager.ServerClientId, "server");
                if (!localHasControl || !TryFind(localControlledId, out _)) throw new InvalidOperationException("Wait for a visible assigned avatar.");
                var record = entities.Resolve(a[0]);
                var offset = Vector(a[1]);
                if (offset.sqrMagnitude > 400 || !record.Alive || !record.Owned || record.Object.GetComponent<UnityEngine.Camera>() == null || record.Object.GetComponent<CameraController>() != null)
                    throw new ArgumentException("Expected a local owned generic camera and offset of at most 20 meters.");
                NetworkAuthority.RequireLocalHierarchy(record.Object);
                controlCamera = record; controlCameraOffset = offset;
                return DynValue.True;
            });
            Bind(module, "detachCamera", 0, 0, a => { var attached = controlCamera != null; controlCamera = null; return DynValue.NewBoolean(attached); });
        }

        private void PollLocalControlCamera()
        {
            if (controlCamera == null) return;
            if (!localHasControl || !controlCamera.Alive || !TryFind(localControlledId, out var target)) { controlCamera = null; return; }
            try
            {
                NetworkAuthority.RequireLocalHierarchy(controlCamera.Object);
                var actor = target.transform;
                var look = localControlState.IsNil() ? actor.forward : ControlIntentPolicy.LookDirection(localControlState.Table.Get("look"));
                var up = actor.up;
                if (Vector3.Cross(look, up).sqrMagnitude < 0.000001f) look = actor.forward;
                var rotation = Quaternion.LookRotation(look, up);
                var position = PredictionReady() ? prediction.RenderPosition : actor.position;
                controlCamera.Object.transform.SetPositionAndRotation(position + rotation * controlCameraOffset, rotation);
            }
            catch (Exception) { controlCamera = null; WarnWire("Local control camera detached after invalid state."); }
        }
    }
}
