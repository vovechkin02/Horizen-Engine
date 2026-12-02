using Unity.Behavior;
using UnityEngine;

namespace Horizen.Gameplay.Behaviors.Graphs
{
    /// <summary>A native string event channel suitable for authored graphs and Lua integration.</summary>
    [CreateAssetMenu(menuName = "Horizen/Behavior Text Channel")]
    public sealed class HorizenTextChannel : EventChannel<string>
    {
    }
}
