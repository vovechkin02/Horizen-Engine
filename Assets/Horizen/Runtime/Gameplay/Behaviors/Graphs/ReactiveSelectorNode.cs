using System;
using System.Collections.Generic;
using Unity.Behavior;
using Horizen.Gameplay.Behaviors.Tasks;
using Opsive.UltimateCharacterController.Character;
using UnityEngine;
using UnityEngine.Scripting;

namespace Horizen.Gameplay.Behaviors.Graphs
{
    /// <summary>Reevaluates pure, linked boolean guards without executing speculative action branches.</summary>
    [Serializable, Preserve]
    public sealed class ReactiveSelectorNode : Composite
    {
        [SerializeReference] public List<BlackboardVariable> Guards = new List<BlackboardVariable>();
        // Postfix expressions reference the native linked operands in Guards. Empty programs support older serialized nodes.
        public List<string> GuardPrograms = new List<string>();
        public string AbortMode;
        public bool Sequence;
        public List<string> BranchAborts = new List<string>();
        [NonSerialized] private Instruction[][] programs;
        [NonSerialized] private bool[] stack;
        [NonSerialized] private int current;
        [NonSerialized] private int frame;
        [NonSerialized] private bool[] previous;

        protected override Status OnStart()
        {
            current = -1;
            frame = Time.frameCount;
            previous = new bool[Children.Count];
            programs = new Instruction[GuardPrograms.Count][];
            for (var i = 0; i < programs.Length; i++)
            {
                var tokens = GuardPrograms[i].Split(' ');
                programs[i] = new Instruction[tokens.Length];
                for (var j = 0; j < tokens.Length; j++) programs[i][j] = new Instruction(tokens[j]);
            }
            stack = new bool[256];
            if (!Sequence) for (var i = 0; i < previous.Length; i++) previous[i] = Allowed(i);
            return Select(0);
        }

        private bool Allowed(int index)
        {
            try { return Evaluate(index); }
            catch (Exception) { return false; }
        }

        private bool Evaluate(int index)
        {
            var relay = BehaviorSignalRelay.Resolve(GameObject);
            if (relay == null || !relay.CanExecute) return false;
            if (programs == null || programs.Length == 0) return Guards[index].ObjectValue is bool allowed && allowed;
            var top = 0;
            foreach (var instruction in programs[index])
            {
                switch (instruction.Operation)
                {
                    case "not": stack[top - 1] = !stack[top - 1]; break;
                    case "and": case "or":
                        var right = stack[--top];
                        stack[top - 1] = instruction.Operation == "and" ? stack[top - 1] && right : stack[top - 1] || right;
                        break;
                    case "operand":
                        stack[top++] = Guards[instruction.Left].ObjectValue is bool value && value;
                        break;
                    case "alive": case "withinDistance": case "visible": case "grounded":
                        stack[top++] = Predicate(relay.gameObject, instruction.Operation, instruction.Left);
                        break;
                    default:
                        stack[top++] = Compare(Guards[instruction.Left].ObjectValue, Guards[instruction.Right].ObjectValue, instruction.Operation);
                        break;
                }
            }
            return top == 1 && stack[0];
        }

        private readonly struct Instruction
        {
            internal readonly string Operation;
            internal readonly int Left, Right;

            internal Instruction(string token)
            {
                Left = Right = 0;
                if (token == "and" || token == "or" || token == "not") Operation = token;
                else if (token.StartsWith("pred:", StringComparison.Ordinal))
                {
                    var parts = token.Split(':');
                    Operation = parts[1];
                    Left = int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture);
                }
                else if (token.StartsWith("cmp:", StringComparison.Ordinal))
                {
                    var parts = token.Split(':');
                    Left = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
                    Right = int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture);
                    Operation = parts[3];
                }
                else
                {
                    Left = int.Parse(token, System.Globalization.CultureInfo.InvariantCulture);
                    Operation = "operand";
                }
            }
        }

        /// <summary>Reads native actor state without allocating movement, combat or task state.</summary>
        private bool Predicate(GameObject actor, string operation, int first)
        {
            if (actor == null) return false;
            if (operation == "grounded")
            {
                var native = actor.GetComponent<UltimateCharacterLocomotion>();
                return native != null && native.Grounded;
            }
            var target = Guards[first].ObjectValue as GameObject;
            if (!TacticalPerception.Living(target)) return false;
            if (operation == "alive") return true;
            var range = (float)Guards[first + 1].ObjectValue;
            if (!(range >= 0 && range <= 10000)) throw new InvalidOperationException("Invalid guard range.");
            if (operation == "withinDistance") return (target.transform.position - actor.transform.position).sqrMagnitude <= range * range;
            var angle = (float)Guards[first + 2].ObjectValue;
            var offset = (Vector3)Guards[first + 4].ObjectValue;
            if (!(angle >= 0 && angle <= 360) || !(offset.sqrMagnitude <= 10000)) throw new InvalidOperationException("Invalid sight guard.");
            return TacticalPerception.Visible(actor, target, range, angle, (int)Guards[first + 3].ObjectValue, offset);
        }

        private static bool Compare(object left, object right, string op)
        {
            if (op == "eq") return Equals(left, right);
            if (op == "ne") return !Equals(left, right);
            if (!(left is int || left is float) || left.GetType() != right?.GetType()) return false;
            var a = Convert.ToDouble(left); var b = Convert.ToDouble(right);
            if (double.IsNaN(a) || double.IsNaN(b) || double.IsInfinity(a) || double.IsInfinity(b)) return false;
            switch (op)
            {
                case "gt": return a > b;
                case "ge": return a >= b;
                case "lt": return a < b;
                case "le": return a <= b;
                default: return false;
            }
        }

        private Status Select(int first)
        {
            for (var i = first; i < Children.Count; i++)
            {
                var allowed = Allowed(i);
                previous[i] = allowed;
                if (!allowed) { if (Sequence) return Status.Failure; continue; }
                current = i;
                var status = StartNode(Children[i]);
                if (status == Status.Success) { if (!Sequence) return status; continue; }
                if (status == Status.Running || status == Status.Waiting) return Status.Running;
                if (Sequence) return Status.Failure;
            }
            current = -1;
            return Sequence ? Status.Success : Status.Failure;
        }

        protected override Status OnUpdate()
        {
            if (current < 0) return Status.Failure;
            if (Sequence)
            {
                var running = Children[current].CurrentStatus;
                if (AbortMode == "self")
                {
                    for (var i = 0; i <= current; i++)
                    {
                        if (Allowed(i)) continue;
                        if (running == Status.Running || running == Status.Waiting) EndNode(Children[current]);
                        return Status.Failure;
                    }
                }
                if (running == Status.Success) return Select(current + 1);
                return running == Status.Running || running == Status.Waiting ? Status.Running : Status.Failure;
            }
            var status = Children[current].CurrentStatus;
            if (status == Status.Success) return Status.Success;
            var runningChild = status == Status.Running || status == Status.Waiting;
            if (runningChild && frame == Time.frameCount) return Status.Running;
            frame = Time.frameCount;
            var promoted = -1;
            for (var i = 0; i < previous.Length; i++)
            {
                var allowed = Allowed(i);
                if (i < current && LowerPriority(i) && allowed && !previous[i] && promoted < 0) promoted = i;
                previous[i] = allowed;
            }
            if (!runningChild) return Select(promoted >= 0 ? promoted : current + 1);
            if (SelfAbort(current) && !previous[current] || promoted >= 0)
            {
                EndNode(Children[current]);
                return Select(promoted >= 0 ? promoted : current + 1);
            }
            return Status.Running;
        }

        private string Mode(int index) => BranchAborts != null && BranchAborts.Count == Children.Count ? BranchAborts[index] : AbortMode;
        private bool SelfAbort(int index) => Mode(index) == "self" || Mode(index) == "both";
        private bool LowerPriority(int index) => Mode(index) == "lowerPriority" || Mode(index) == "both";
    }
}
