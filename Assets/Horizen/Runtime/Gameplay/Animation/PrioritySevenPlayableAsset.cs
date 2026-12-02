using UnityEngine;
using UnityEngine.Playables;

namespace Horizen.Gameplay.Animation
{
    /// <summary>Minimal native PlayableAsset for director lifecycle qualification without an optional Timeline assembly dependency.</summary>
    public sealed class PrioritySevenPlayableAsset : PlayableAsset
    {
        public override double duration => 2;
        public override Playable CreatePlayable(PlayableGraph graph, GameObject owner) => Playable.Create(graph);
    }
}
