using UnityEngine;

namespace Horizen.Gameplay.Behaviors.Tasks
{
    /// <summary>Connects a private local graph host to its actual server-owned NPC without altering NGO component layouts.</summary>
    public sealed class BehaviorExecutionHost : MonoBehaviour
    {
        internal BehaviorSignalRelay Relay;
    }
}
