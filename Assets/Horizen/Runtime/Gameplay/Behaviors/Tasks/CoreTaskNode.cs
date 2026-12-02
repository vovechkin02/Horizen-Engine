using System;
using System.Collections.Generic;
using Horizen.Networking;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;
using Opsive.UltimateCharacterController.Character;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.Scripting;
using Action = Unity.Behavior.Action;

namespace Horizen.Gameplay.Behaviors.Tasks
{
    /// <summary>A native action node whose fixed catalog operation runs under Unity Behavior's scheduler.</summary>
    [Serializable, Preserve]
    public sealed class CoreTaskNode : Action
    {
        public string Operation;
        [SerializeReference] public List<BlackboardVariable> Arguments = new List<BlackboardVariable>();
        [SerializeReference] public BlackboardVariable Output;
        [SerializeReference] public List<BlackboardVariable> Outputs = new List<BlackboardVariable>();
        [NonSerialized] internal BehaviorTaskServices.Request Deferred;
        [NonSerialized] internal LuaOperation AssetRequest;
        [NonSerialized] internal ResourceScope AssetScope;
        [NonSerialized] internal Quaternion AssetRotation;
        internal BehaviorTaskServices Services => Relay.TaskServices;
        internal Status StoreComponents(params float[] values)
        {
            if (Outputs.Count != values.Length) return Status.Failure;
            foreach (var value in values) if (!Finite(value)) return Status.Failure;
            for (var i = 0; i < values.Length; i++) Outputs[i].ObjectValue = values[i];
            return Status.Success;
        }
        [NonSerialized] private bool warned;
        [NonSerialized] internal TacticalMotion Motion;
        [NonSerialized] internal object TaskState;
        [NonSerialized] internal System.Action Cleanup;
        [NonSerialized] internal int Cursor;
        [NonSerialized] internal float Deadline;
        [NonSerialized] internal Vector3 Point;
        [NonSerialized] internal bool HasPoint;
        [NonSerialized] internal GameObject Subject;
        internal BehaviorSignalRelay Relay => BehaviorSignalRelay.Resolve(GameObject);
        internal GameObject Actor => Relay == null ? null : Relay.gameObject;

        internal T Arg<T>(int index) => (T)Arguments[index].ObjectValue;
        internal Status Store(object value)
        {
            if (Output == null) return Status.Failure;
            if (value is float number && (float.IsNaN(number) || float.IsInfinity(number))) return Status.Failure;
            if (value is Vector3 vector && (!Finite(vector.x) || !Finite(vector.y) || !Finite(vector.z))) return Status.Failure;
            if (value is Vector2 v2 && (!Finite(v2.x) || !Finite(v2.y))) return Status.Failure;
            if (value is Vector4 v4 && (!Finite(v4.x) || !Finite(v4.y) || !Finite(v4.z) || !Finite(v4.w))) return Status.Failure;
            if (value is Quaternion rotation && (!Finite(rotation.x) || !Finite(rotation.y) || !Finite(rotation.z) || !Finite(rotation.w))) return Status.Failure;
            if (value is string text && text.Length > 4096) return Status.Failure;
            if (value is System.Collections.IList list && list.Count > 128) return Status.Failure;
            Output.ObjectValue = value;
            return Status.Success;
        }
        private static bool Finite(float number) => !float.IsNaN(number) && !float.IsInfinity(number);
        internal GameObject Target(bool mutation = false)
        {
            var target = Arg<GameObject>(0);
            if (target == null) throw new InvalidOperationException("Missing task target.");
            if (mutation)
            {
                NetworkAuthority.RequireLocalHierarchy(target);
                if (target.GetComponentInParent<EntityRelay>(true) == null || target.GetComponentInParent<EntityRelay>(true).Owner == null) throw new InvalidOperationException("Task mutations require a registered entity hierarchy.");
                if (target.GetComponentInParent<UltimateCharacterLocomotion>(true) != null || target.GetComponentInChildren<UltimateCharacterLocomotion>(true) != null)
                    throw new InvalidOperationException("Use the UCC task adapter for character mutations.");
            }
            return target;
        }
        internal T Component<T>(bool mutation = false) where T : Component
        {
            var component = Target(mutation).GetComponent<T>();
            if (component == null) throw new InvalidOperationException("Missing task component: " + typeof(T).Name);
            return component;
        }
        protected override Status OnStart()
        {
            Deferred = null;
            AssetRequest = null;
            AssetScope = null;
            Cursor = 0;
            Deadline = 0;
            HasPoint = false;
            Subject = null;
            TaskState = null;
            return Execute();
        }

        /// <summary>Releases only commands owned by this action when the native scheduler ends it.</summary>
        protected override void OnEnd()
        {
            if (Deferred != null && !Deferred.Done) Deferred.Cancelled = true;
            Deferred = null;
            AssetRequest?.Dispose();
            AssetRequest = null;
            try { AssetScope?.Dispose(); }
            catch (Exception exception) { Debug.LogWarning("Horizen task asset cleanup: " + exception.Message); }
            AssetScope = null;
            try { Motion?.Dispose(); }
            finally
            {
                Motion = null;
                TaskState = null;
                var cleanup = Cleanup;
                Cleanup = null;
                try { cleanup?.Invoke(); }
                catch (Exception exception) { Debug.LogWarning("Horizen task cleanup: " + exception.Message); }
            }
        }
        protected override Status OnUpdate() => Execute();
        private Status Execute()
        {
            try
            {
                if (Relay == null || !Relay.CanExecute) return Status.Failure;
                if (Relay.ServerMode && !CoreTaskCatalog.NetworkAllowed(Operation)) return Status.Failure;
                if (Relay.ServerMode && Operation.StartsWith("UCC/", StringComparison.Ordinal)) return CoreTaskCatalog.ExecuteNetworkUcc(this);
                return CoreTaskCatalog.Get(Operation).Execute(this);
            }
            catch (Exception exception)
            {
                if (!warned) { warned = true; Debug.LogWarning("Horizen task " + Operation + ": " + exception.Message, GameObject); }
                return Status.Failure;
            }
        }
    }
}
