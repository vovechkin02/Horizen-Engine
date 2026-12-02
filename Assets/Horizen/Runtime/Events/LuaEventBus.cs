using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Horizen.Lifetimes;
using MoonSharp.Interpreter;

namespace Horizen.Events
{
    /// <summary>Bounded, deferred events with ordered, scope-owned subscriptions.</summary>
    public sealed class LuaEventBus : IDisposable
    {
        private readonly Script script;
        private readonly Action<ResourceScope, DynValue, DynValue[]> invoke;
        private readonly List<Subscription> subscriptions = new List<Subscription>();
        private readonly Queue<Delivery> queue = new Queue<Delivery>();
        private readonly ConditionalWeakTable<Table, Subscription> tokens = new ConditionalWeakTable<Table, Subscription>();
        private bool disposed;
        internal int SubscriptionCount => subscriptions.Count;
        internal int QueuedCount => queue.Count;

        public LuaEventBus(Script script, Action<ResourceScope, DynValue, DynValue[]> invoke)
        {
            this.script = script;
            this.invoke = invoke;
        }

        public DynValue Subscribe(string name, DynValue callback, ResourceScope scope, bool once = false, ResourceScope targetScope = null)
        {
            if (disposed) throw new ObjectDisposedException(nameof(LuaEventBus));
            if (callback.Type != DataType.Function) throw new ScriptRuntimeException("Expected an event callback function.");
            if (subscriptions.Count >= 1024) throw new ScriptRuntimeException("Too many event subscriptions.");
            var sub = new Subscription(this, name, callback, scope, once, targetScope);
            subscriptions.Add(sub);
            var token = new Table(script);
            tokens.Add(token, sub);
            return DynValue.NewTable(token);
        }

        public bool Unsubscribe(DynValue token)
        {
            if (token.Type != DataType.Table || !tokens.TryGetValue(token.Table, out var sub))
                throw new ScriptRuntimeException("Expected an event subscription.");
            if (sub.Closed) return false;
            ExecutionPolicy.RequireOwnership(sub.Scope);
            sub.Dispose();
            return true;
        }

        public void Emit(string name, DynValue payload) => EmitBatch(new[] { (name, payload) });

        /// <summary>Reserves all deferred deliveries before publishing any part of a construction batch.</summary>
        internal void EmitBatch(IEnumerable<(string Name, DynValue Payload)> events)
        {
            if (disposed) throw new ObjectDisposedException(nameof(LuaEventBus));
            var deliveries = new List<Delivery>();
            foreach (var item in events)
            {
                var targets = subscriptions.FindAll(sub => sub.Name == item.Name && sub.Scope.CanExecuteScript);
                if (targets.Count == 0) continue;
                if (queue.Count + deliveries.Count >= 1024) throw new ScriptRuntimeException("Event queue capacity exceeded.");
                deliveries.Add(new Delivery(targets, item.Payload));
            }
            foreach (var delivery in deliveries) queue.Enqueue(delivery);
        }

        public void Dispatch()
        {
            foreach (var subscription in subscriptions.ToArray())
                if (!subscription.Scope.CanExecuteScript) subscription.Dispose();
            var count = queue.Count;
            for (var i = 0; i < count && queue.Count != 0; i++)
            {
                var delivery = queue.Dequeue();
                foreach (var sub in delivery.Targets)
                {
                    if (sub.Closed || !sub.Scope.CanExecuteScript) continue;
                    var callback = sub.Callback;
                    if (sub.Once) sub.Dispose();
                    invoke(sub.Scope, callback, new[] { delivery.Payload });
                }
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            while (subscriptions.Count != 0) subscriptions[subscriptions.Count - 1].Dispose();
            queue.Clear();
        }

        private sealed class Delivery
        {
            internal readonly List<Subscription> Targets;
            internal readonly DynValue Payload;
            internal Delivery(List<Subscription> targets, DynValue payload)
            {
                Targets = targets;
                Payload = payload;
            }
        }

        private sealed class Subscription : IDisposable
        {
            private readonly LuaEventBus owner;
            private readonly ResourceScope.Registration registration;
            private readonly ResourceScope.Registration targetRegistration;
            internal readonly string Name;
            internal DynValue Callback;
            internal readonly ResourceScope Scope;
            internal readonly bool Once;
            internal bool Closed { get; private set; }

            internal Subscription(LuaEventBus owner, string name, DynValue callback, ResourceScope scope, bool once, ResourceScope targetScope)
            {
                this.owner = owner;
                Name = name;
                Callback = callback;
                Scope = scope;
                Once = once;
                registration = scope.Track(this);
                try { if (targetScope != null && targetScope != scope) targetRegistration = targetScope.TrackDependency(this); }
                catch { registration.Dispose(); throw; }
            }

            public void Dispose()
            {
                if (Closed) return;
                Closed = true;
                registration.Dispose();
                targetRegistration?.Dispose();
                owner.subscriptions.Remove(this);
                Callback = null;
            }
        }
    }
}
