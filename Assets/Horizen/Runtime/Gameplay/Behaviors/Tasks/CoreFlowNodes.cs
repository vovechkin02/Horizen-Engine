using System;
using System.Collections.Generic;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.Scripting;

namespace Horizen.Gameplay.Behaviors.Tasks
{
    /// <summary>Native Unity Behavior composite with Behavior Designer fail-fast, shuffled and scored traversal semantics.</summary>
    [Serializable, Preserve]
    public sealed class CoreComposite : Composite
    {
        public string Mode;
        public bool UseSeed;
        public int Seed;
        [SerializeReference] public List<BlackboardVariable> Scores = new List<BlackboardVariable>();
        [NonSerialized] private List<int> order;
        [NonSerialized] private int cursor;
        [NonSerialized] private int current;
        [NonSerialized] private int evaluationFrame;
        [NonSerialized] private HashSet<int> failed;
        [NonSerialized] private System.Random random;

        protected override Status OnStart()
        {
            if (Mode == "parallel")
            {
                foreach (var child in Children)
                    if (StartNode(child) == Status.Failure) return Status.Failure;
                return ParallelStatus();
            }
            order = new List<int>(Children.Count);
            for (var i = 0; i < Children.Count; i++) order.Add(i);
            cursor = 0;
            evaluationFrame = Time.frameCount;
            failed = new HashSet<int>();
            if (Mode == "randomSequence" || Mode == "randomSelector")
            {
                if (random == null) random = UseSeed ? new System.Random(Seed) : new System.Random();
                for (var i = order.Count - 1; i > 0; i--)
                {
                    var j = random.Next(i + 1);
                    var temporary = order[i]; order[i] = order[j]; order[j] = temporary;
                }
            }
            if (Mode == "prioritySelector") order.Sort((a, b) => { var comparison = Score(b).CompareTo(Score(a)); return comparison != 0 ? comparison : a.CompareTo(b); });
            current = Mode == "utilitySelector" ? Best() : order[0];
            return Advance(StartNode(Children[current]));
        }

        private float Score(int index) => (float)Scores[index].ObjectValue;
        private int Best()
        {
            var best = -1;
            for (var i = 0; i < Children.Count; i++)
                if (!failed.Contains(i) && (best < 0 || Score(i) > Score(best))) best = i;
            return best;
        }

        protected override Status OnUpdate()
        {
            if (Mode == "parallel") return ParallelStatus();
            if (Mode == "selectorEvaluator") return ReevaluateSelector();
            var status = Children[current].CurrentStatus;
            if (Mode == "utilitySelector" && (status == Status.Running || status == Status.Waiting))
            {
                var next = Best();
                if (next != current)
                {
                    EndNode(Children[current]);
                    current = next;
                    return Advance(StartNode(Children[current]));
                }
            }
            return Advance(status);
        }

        /// <summary>Rechecks higher-priority branches and interrupts the current child when a candidate becomes viable.</summary>
        private Status ReevaluateSelector()
        {
            var status = Children[current].CurrentStatus;
            if (status == Status.Success) return Status.Success;
            if (evaluationFrame == Time.frameCount) return Advance(status);
            evaluationFrame = Time.frameCount;
            for (var i = 0; i < current; i++)
            {
                var candidate = StartNode(Children[i]);
                if (candidate != Status.Success && candidate != Status.Running && candidate != Status.Waiting) continue;
                if (status == Status.Running || status == Status.Waiting) EndNode(Children[current]);
                current = i;
                cursor = i;
                return candidate == Status.Success ? Status.Success : Status.Running;
            }
            return Advance(status);
        }

        private Status ParallelStatus()
        {
            var pending = false;
            foreach (var child in Children)
            {
                if (child.CurrentStatus == Status.Failure || child.CurrentStatus == Status.Interrupted) return Status.Failure;
                if (child.CurrentStatus != Status.Success) pending = true;
            }
            return pending ? Status.Waiting : Status.Success;
        }

        private Status Advance(Status status)
        {
            while (true)
            {
                if (status == Status.Running || status == Status.Waiting) return Mode == "utilitySelector" || Mode == "selectorEvaluator" ? Status.Running : Status.Waiting;
                if (status == Status.Interrupted || status == Status.Uninitialized) return Status.Failure;
                var sequence = Mode == "randomSequence";
                if (sequence && status == Status.Failure || !sequence && status == Status.Success) return status;
                if (Mode == "utilitySelector")
                {
                    failed.Add(current);
                    current = Best();
                    if (current < 0) return Status.Failure;
                }
                else
                {
                    if (++cursor >= order.Count) return sequence ? Status.Success : Status.Failure;
                    current = order[cursor];
                }
                status = StartNode(Children[current]);
            }
        }
    }

    /// <summary>Native decorator implementing guarded execution and bounded repetition without a second scheduler.</summary>
    [Serializable, Preserve]
    public sealed class CoreDecorator : Modifier
    {
        public string Mode;
        public bool Reevaluate;
        public bool EndOnFailure;
        public string GuardKey;
        public int MaximumAccess;
        public bool WaitForAccess;
        [NonSerialized] private BehaviorSignalRelay guardRelay;
        [NonSerialized] private bool acquired;
        [NonSerialized] private bool interruptRegistered;
        [SerializeReference] public BlackboardVariable Count;
        [SerializeReference] public BlackboardVariable Left;
        [SerializeReference] public BlackboardVariable Right;
        public ConditionOperator Operator;
        [NonSerialized] private int completed;
        [NonSerialized] private int frame;

        private bool Allowed() => ConditionUtils.Evaluate((object)Left, new BlackboardVariable<ConditionOperator>(Operator), (object)Right);
        protected override Status OnStart()
        {
            completed = 0;
            frame = Time.frameCount;
            if (Mode == "interrupt")
            {
                guardRelay = BehaviorSignalRelay.Resolve(GameObject);
                interruptRegistered = guardRelay != null && guardRelay.RegisterInterrupt(GuardKey);
                if (!interruptRegistered) return Status.Failure;
                return Result(StartNode(Child));
            }
            if (Mode == "taskGuard") return StartGuarded();
            if (Mode == "conditionalEvaluator" && !Allowed()) return Status.Failure;
            return Result(StartNode(Child));
        }
        protected override Status OnUpdate()
        {
            if (Mode == "interrupt")
            {
                var interrupted = guardRelay == null ? null : guardRelay.ReadInterrupt(GuardKey);
                if (interrupted.HasValue)
                {
                    if (Child.CurrentStatus == Status.Running || Child.CurrentStatus == Status.Waiting) EndNode(Child);
                    return interrupted.Value ? Status.Success : Status.Failure;
                }
            }
            if (Mode == "taskGuard" && !acquired) return StartGuarded();
            if (Mode == "conditionalEvaluator" && Reevaluate && !Allowed())
            {
                EndNode(Child);
                return Status.Failure;
            }
            var status = Child.CurrentStatus;
            if (status == Status.Running || status == Status.Waiting) return Mode == "interrupt" || Mode == "conditionalEvaluator" && Reevaluate ? Status.Running : Status.Waiting;
            if (Mode == "returnFailure") return Status.Failure;
            if (Mode == "conditionalEvaluator" || Mode == "taskGuard" || Mode == "interrupt") return status;
            if (frame == Time.frameCount) return Status.Running;
            frame = Time.frameCount;
            if (Mode == "untilFailure" && status == Status.Failure || Mode == "untilSuccess" && status == Status.Success) return status;
            if (Mode == "repeater")
            {
                if (EndOnFailure && status == Status.Failure) return Status.Failure;
                var limit = (int)Count.ObjectValue;
                if (limit < 0) return Status.Failure;
                if (limit > 0 && ++completed >= limit) return status;
            }
            if (status == Status.Interrupted || status == Status.Uninitialized) return Status.Failure;
            return Result(StartNode(Child));
        }
        /// <summary>Acquires an agent-local named guard and starts the child only after acquisition.</summary>
        private Status StartGuarded()
        {
            guardRelay = BehaviorSignalRelay.Resolve(GameObject);
            if (guardRelay == null) return Status.Failure;
            acquired = guardRelay.Acquire(GuardKey, MaximumAccess);
            if (!acquired) return WaitForAccess ? Status.Running : Status.Failure;
            return Result(StartNode(Child));
        }

        /// <summary>Releases guard ownership on completion, interruption or graph shutdown.</summary>
        protected override void OnEnd()
        {
            if (interruptRegistered && guardRelay != null) guardRelay.UnregisterInterrupt(GuardKey);
            interruptRegistered = false;
            if (acquired && guardRelay != null) guardRelay.Release(GuardKey);
            acquired = false;
            guardRelay = null;
        }

        private Status Result(Status status)
        {
            if (status == Status.Running || status == Status.Waiting) return Mode == "interrupt" || Mode == "conditionalEvaluator" && Reevaluate ? Status.Running : Status.Waiting;
            if (Mode == "returnFailure") return Status.Failure;
            if (Mode == "conditionalEvaluator" || Mode == "taskGuard" || Mode == "interrupt") return status;
            return Status.Running;
        }
    }
}
