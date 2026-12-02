using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.Scripting;

namespace Horizen.Gameplay.Behaviors.Graphs
{
    /// <summary>Selects a precompiled native subtree using a linked one-based integer.</summary>
    [Serializable, Preserve]
    public sealed class SwitchSubgraphNode : Composite
    {
        [SerializeReference] public BlackboardVariable Selection;
        [NonSerialized] private int active = -1;

        protected override Status OnStart()
        {
            active = -1;
            return Select();
        }

        private int Selected() => Selection.ObjectValue is int index && index >= 1 && index <= Children.Count ? index - 1 : -1;

        private Status Select()
        {
            active = Selected();
            if (active < 0) return Status.Failure;
            var result = StartNode(Children[active]);
            return result == Status.Waiting ? Status.Running : result;
        }

        protected override Status OnUpdate()
        {
            if (active < 0) return Status.Failure;
            if (Selected() != active)
            {
                var status = Children[active].CurrentStatus;
                if (status == Status.Running || status == Status.Waiting) EndNode(Children[active]);
                return Select();
            }
            var current = Children[active].CurrentStatus;
            return current == Status.Running || current == Status.Waiting ? Status.Running : current == Status.Success ? Status.Success : Status.Failure;
        }
    }
}
