using System;
using Horizen.Networking;
using Opsive.UltimateCharacterController.Character.MovementTypes;
using UnityEngine;
using UnityEngine.Scripting;

namespace Horizen.Characters.Control
{
    /// <summary>Executes a bounded, Lua-configured native input transform without invoking the Lua VM during simulation.</summary>
    [Serializable, Preserve]
    public abstract class LuaMovementType : MovementType
    {
        [NonSerialized] internal LuaCapabilityDefinition Definition;
        private bool Available => Definition != null && !NetworkAuthority.SessionActive && !NetworkAuthority.IsNetworked(m_GameObject);

        public override Vector2 GetInputVector(Vector2 inputVector)
        {
            if (!Available) return Vector2.zero;
            var magnitude = inputVector.magnitude;
            if (magnitude <= Definition.Deadzone) return Vector2.zero;
            if (Definition.Deadzone > 0) inputVector = inputVector.normalized * Mathf.Clamp01((magnitude - Definition.Deadzone) / (1 - Definition.Deadzone));
            var x = inputVector.x * Definition.HorizontalScale; var y = inputVector.y * Definition.ForwardScale;
            var angle = Definition.InputRotation * Mathf.Deg2Rad; var sine = Mathf.Sin(angle); var cosine = Mathf.Cos(angle);
            return Vector2.ClampMagnitude(new Vector2(x * cosine - y * sine, x * sine + y * cosine) * Definition.InputScale, 1);
        }

        public override float GetDeltaYawRotation(float horizontal, float forward, float cameraHorizontal, float cameraVertical)
        {
            if (!Available) return 0;
            var yaw = 0f;
            if (Definition.Facing == "camera") yaw = cameraHorizontal;
            else if (Definition.Facing == "input" && horizontal * horizontal + forward * forward > 0.0001f)
                yaw = Mathf.Atan2(horizontal, forward) * Mathf.Rad2Deg;
            return Mathf.Clamp(yaw, -Definition.TurnLimit, Definition.TurnLimit);
        }
    }

    [Serializable, Preserve]
    public sealed class LuaFirstPersonMovement : LuaMovementType
    {
        public override bool FirstPersonPerspective => true;
    }

    [Serializable, Preserve]
    public sealed class LuaThirdPersonMovement : LuaMovementType
    {
        public override bool FirstPersonPerspective => false;
    }
}
