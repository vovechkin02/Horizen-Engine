using Opsive.UltimateCharacterController.Character;
using UnityEngine;

namespace Horizen.Gameplay.Cameras
{
    /// <summary>Provides an initialized, transform-based look source while a local player is unpossessed.</summary>
    [DisallowMultipleComponent]
    public sealed class DetachedLookSource : MonoBehaviour, ILookSource
    {
        public GameObject GameObject => gameObject;
        public Transform Transform => transform;
        public float LookDirectionDistance => 100;
        public float Pitch => 0;
        public Vector3 LookPosition(bool characterLookPosition) => transform.position + transform.up * 1.6f;
        public Vector3 LookDirection(bool characterLookDirection) => transform.forward;
        public Vector3 LookDirection(Vector3 lookPosition, bool characterLookDirection, int layerMask, bool includeRecoil, bool includeMovementSpread) => transform.forward;
    }
}
