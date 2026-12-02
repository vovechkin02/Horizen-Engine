using UnityEngine;

namespace Horizen.Entities
{
    /// <summary>Collects Unity notifications without reentering the Lua VM from native callbacks.</summary>
    [DisallowMultipleComponent]
    public sealed class EntityRelay : MonoBehaviour
    {
        internal EntityService Owner;
        internal long EntityId;

        private void OnDestroy() => Owner?.NotifyDestroyed(EntityId);
        private void OnTriggerEnter(Collider other) => Trigger("onTriggerEnter", other);
        private void OnTriggerStay(Collider other) => Trigger("onTriggerStay", other);
        private void OnTriggerExit(Collider other) => Trigger("onTriggerExit", other);
        private void OnCollisionEnter(Collision collision) => Collide("onCollisionEnter", collision);
        private void OnCollisionStay(Collision collision) => Collide("onCollisionStay", collision);
        private void OnCollisionExit(Collision collision) => Collide("onCollisionExit", collision);

        private void OnTriggerEnter2D(Collider2D other) => Trigger2D("onTriggerEnter2D", other);
        private void OnTriggerStay2D(Collider2D other) => Trigger2D("onTriggerStay2D", other);
        private void OnTriggerExit2D(Collider2D other) => Trigger2D("onTriggerExit2D", other);
        private void OnCollisionEnter2D(Collision2D collision) => Collide2D("onCollisionEnter2D", collision);
        private void OnCollisionStay2D(Collision2D collision) => Collide2D("onCollisionStay2D", collision);
        private void OnCollisionExit2D(Collision2D collision) => Collide2D("onCollisionExit2D", collision);

        private void Trigger2D(string name, Collider2D other)
        {
            if (other != null) Owner?.NotifyPhysics(EntityId, name, other.gameObject, Vector3.zero, Vector3.zero, false);
        }

        private void Collide2D(string name, Collision2D collision)
        {
            if (collision != null) Owner?.NotifyPhysics(EntityId, name, collision.gameObject,
                collision.relativeVelocity, collision.contactCount > 0 ? (Vector3)collision.GetContact(0).point : Vector3.zero, collision.contactCount > 0);
        }

        /// <summary>Animation clips may invoke this function with a string parameter.</summary>
        public void HorizenAnimationEvent(string value) => Owner?.NotifyAnimation(EntityId, value);

        private void Trigger(string name, Collider other)
        {
            if (other != null) Owner?.NotifyPhysics(EntityId, name, other.gameObject, Vector3.zero, Vector3.zero, false);
        }

        private void Collide(string name, Collision collision)
        {
            if (collision != null) Owner?.NotifyPhysics(EntityId, name, collision.gameObject,
                collision.relativeVelocity, collision.contactCount > 0 ? collision.GetContact(0).point : Vector3.zero, collision.contactCount > 0);
        }
    }
}
