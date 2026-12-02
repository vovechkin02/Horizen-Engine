using System;
using System.Collections.Generic;
using Unity.Behavior;
using UnityEngine;
using Status = Unity.Behavior.Node.Status;

namespace Horizen.Gameplay.Behaviors.Tasks
{
    /// <summary>Explicit task signatures and executable adapters. No script-controlled reflection or arbitrary method invocation.</summary>
    internal static partial class CoreTaskCatalog
    {
        internal sealed class Descriptor
        {
            internal readonly Type Result;
            internal readonly (string Name, Type Type)[] Arguments;
            internal readonly Func<CoreTaskNode, Status> Execute;
            internal Descriptor(Type result, Func<CoreTaskNode, Status> execute, params (string, Type)[] arguments)
            { Result = result; Execute = execute; Arguments = arguments; }
        }
        private static readonly Dictionary<string, Descriptor> Entries = new Dictionary<string, Descriptor>(StringComparer.Ordinal);
        static CoreTaskCatalog()
        {
            RegisterValues();
            RegisterUnity();
            RegisterExtra();
            RegisterSignals();
            RegisterMovement();
            RegisterUcc();
            RegisterDeathmatch();
            RegisterTactics();
            RegisterCompletion();
            Add("Actions/Idle", null, n => Status.Running);
            Add("Conditionals/RandomProbability", null, n => Test(UnityEngine.Random.value < Mathf.Clamp01(n.Arg<float>(0))), ("probability", typeof(float)));
        }
        internal static IEnumerable<string> Names => Entries.Keys;
        internal static Descriptor Get(string name) => Entries.TryGetValue(name, out var entry) ? entry : throw new InvalidOperationException("Unknown core task: " + name);
        private static void Add(string name, Type result, Func<CoreTaskNode, Status> run, params (string, Type)[] arguments) => Entries.Add(name, new Descriptor(result, run, arguments));

        private static void RegisterSignals()
        {
            Add("Actions/SendEvent", null, n => Test(n.Target().GetComponent<BehaviorSignalRelay>()?.Send(n.Arg<string>(1), n.Arg<string>(2)) == true), ("target", typeof(GameObject)), ("name", typeof(string)), ("payload", typeof(string)));
            Add("Conditionals/HasReceivedEvent", typeof(string), n =>
            {
                var relay = n.Target().GetComponent<BehaviorSignalRelay>();
                return relay != null && relay.Receive(n.Arg<string>(1), out var payload) ? n.Store(payload) : Status.Failure;
            }, ("target", typeof(GameObject)), ("name", typeof(string)));
            foreach (var name in new[] { "HasEnteredCollision", "HasExitedCollision", "HasEnteredTrigger", "HasExitedTrigger", "HasEnteredCollision2D", "HasExitedCollision2D", "HasEnteredTrigger2D", "HasExitedTrigger2D", "HasColliderHit" })
            {
                var path = name == "HasColliderHit" ? "Unity/CharacterController/" + name : "Conditionals/Physics/" + name;
                Add(path, typeof(GameObject), n =>
                {
                    var relay = n.Target().GetComponent<BehaviorSignalRelay>();
                    return relay != null && relay.Contact(name, n.Arg<string>(1), out var other) ? n.Store(other) : Status.Failure;
                }, ("target", typeof(GameObject)), ("tag", typeof(string)));
            }
        }
        private static Status Test(bool result) => result ? Status.Success : Status.Failure;
        private static Status Done(System.Action action) { action(); return Status.Success; }
        private static void Unary<T, R>(string name, Func<T, R> operation) => Add(name, typeof(R), n => n.Store(operation(n.Arg<T>(0))), ("value", typeof(T)));
        private static void Binary<T, R>(string name, Func<T, T, R> operation) => Add(name, typeof(R), n => n.Store(operation(n.Arg<T>(0), n.Arg<T>(1))), ("a", typeof(T)), ("b", typeof(T)));
        private static void Compare<T>(string name) => Add(name, null, n => Test(ConditionUtils.Evaluate((object)n.Arguments[0], new BlackboardVariable<ConditionOperator>(ParseOperator(n.Arg<string>(2))), (object)n.Arguments[1])), ("a", typeof(T)), ("b", typeof(T)), ("operator", typeof(string)));
        internal static ConditionOperator ParseOperator(string op) => op switch
        {
            "eq" => ConditionOperator.Equal, "ne" => ConditionOperator.NotEqual, "gt" => ConditionOperator.Greater,
            "lt" => ConditionOperator.Lower, "ge" => ConditionOperator.GreaterOrEqual, "le" => ConditionOperator.LowerOrEqual,
            _ => throw new ArgumentException("Unknown comparison operator.")
        };
        private static void Property<C,T>(string group, string name, Func<C,T> get, System.Action<C,T> set = null) where C : Component
        {
            if (get != null) Add("Unity/" + group + "/Get" + name, typeof(T), n => n.Store(get(n.Component<C>())), ("target", typeof(GameObject)));
            if (set != null) Add("Unity/" + group + "/Set" + name, null, n => Done(() => set(n.Component<C>(true), n.Arg<T>(1))), ("target", typeof(GameObject)), ("value", typeof(T)));
        }
        private static void ComponentTest<C>(string name, Func<C,bool> test) where C : Component => Add(name, null, n => Test(test(n.Component<C>())), ("target", typeof(GameObject)));
        private static void ComponentCall<C>(string name, System.Action<C> call) where C : Component => Add(name, null, n => Done(() => call(n.Component<C>(true))), ("target", typeof(GameObject)));
        private static void ComponentCall<C,T>(string name, System.Action<C,T> call) where C : Component => Add(name, null, n => Done(() => call(n.Component<C>(true), n.Arg<T>(1))), ("target", typeof(GameObject)), ("value", typeof(T)));
        private static void ComponentCall<C,T,U>(string name, System.Action<C,T,U> call) where C : Component => Add(name, null, n => Done(() => call(n.Component<C>(true), n.Arg<T>(1), n.Arg<U>(2))), ("target", typeof(GameObject)), ("a", typeof(T)), ("b", typeof(U)));
    }
}
