using System;
using System.Collections.Generic;

namespace Horizen.Lifetimes
{
    /// <summary>Owns resources and child scopes, releasing them in reverse registration order.</summary>
    public sealed class ResourceScope : IDisposable
    {
        private readonly LinkedList<IDisposable> resources = new LinkedList<IDisposable>();
        private Registration parentRegistration;
        private ResourceScope parent;
        private bool allocationsClosed;
        public bool IsDisposed { get; private set; }
        internal bool IsolateScriptFailures { get; set; }
        internal bool RestrictScopeAccess { get; set; }
        // Only trusted registered server endpoint invocation scopes grant server commands.
        internal bool ServerGameplay { get; set; }
        internal bool AllowsServerGameplay
        {
            get
            {
                for (var scope = this; scope != null; scope = scope.parent)
                    if (scope.RestrictScopeAccess && !scope.ServerGameplay) return false;
                return true;
            }
        }
        internal Func<bool> ScriptExecutionGuard { get; set; }
        internal bool CanExecuteScript => !IsDisposed && (ScriptExecutionGuard?.Invoke() ?? true) && (parent?.CanExecuteScript ?? true);
        internal bool HasIsolatedScriptFailures => IsolateScriptFailures || (parent?.HasIsolatedScriptFailures ?? false);
        internal bool HasRestrictedScopeAccess => RestrictScopeAccess || (parent?.HasRestrictedScopeAccess ?? false);
        internal bool AllocationsClosed => IsDisposed || allocationsClosed || (parent?.AllocationsClosed ?? false);
        public string Name { get; }

        internal void StopAllocations() => allocationsClosed = true;
        internal void RequireAllocations()
        {
            if (AllocationsClosed) throw new ObjectDisposedException(Name, "Resource allocation lifetime is closed.");
        }

        /// <summary>Explicit script release checks ownership; native teardown may still release dependent resources.</summary>
        internal void CloseFromScript()
        {
            ExecutionPolicy.RequireOwnership(this);
            Dispose();
        }

        public ResourceScope(string name) => Name = name ?? throw new ArgumentNullException(nameof(name));

        public ResourceScope CreateChild(string name)
        {
            ExecutionPolicy.RequireAllocation(this);
            return CreateChildCore(name);
        }

        /// <summary>Only native borrowed-entity discovery may create an engine-owned observation scope.</summary>
        internal ResourceScope CreateObservationScope(string name)
        {
            RequireAllocations();
            return CreateChildCore(name);
        }

        private ResourceScope CreateChildCore(string name)
        {
            var child = new ResourceScope(name);
            child.parentRegistration = TrackDependency(child);
            child.parent = this;
            return child;
        }

        /// <summary>Checks ancestry without exposing ownership mutation.</summary>
        public bool IsWithin(ResourceScope ancestor)
        {
            for (var scope = this; scope != null; scope = scope.parent)
                if (scope == ancestor) return true;
            return false;
        }

        /// <summary>Checks whether a callback can allocate into or close another scope.</summary>
        internal bool AllowsScope(ResourceScope target)
        {
            for (var current = this; current != null; current = current.parent)
            {
                if (current.RestrictScopeAccess && !target.IsWithin(current))
                    return false;
            }
            return true;
        }

        /// <summary>Registers ownership; disposing the registration only detaches ownership.</summary>
        public Registration Track(IDisposable resource)
        {
            ExecutionPolicy.RequireAllocation(this);
            return TrackDependency(resource);
        }

        /// <summary>Secondary native cancellation link, not a transfer of script ownership.</summary>
        internal Registration TrackDependency(IDisposable resource)
        {
            RequireAllocations();
            if (resource == null) throw new ArgumentNullException(nameof(resource));
            return new Registration(resources, resources.AddLast(resource));
        }

        public void Dispose()
        {
            if (IsDisposed) return;
            IsDisposed = true;
            parentRegistration?.Dispose();
            parentRegistration = null;
            List<Exception> failures = null;
            while (resources.Last != null)
            {
                var resource = resources.Last.Value;
                resources.RemoveLast();
                try { resource.Dispose(); }
                catch (Exception exception) { (failures ??= new List<Exception>()).Add(exception); }
            }
            if (failures != null) throw new AggregateException($"Errors releasing scope '{Name}'.", failures);
        }

        public sealed class Registration : IDisposable
        {
            private LinkedList<IDisposable> list;
            private LinkedListNode<IDisposable> node;
            internal Registration(LinkedList<IDisposable> list, LinkedListNode<IDisposable> node)
            {
                this.list = list;
                this.node = node;
            }
            public void Dispose()
            {
                if (node != null && node.List == list) list.Remove(node);
                node = null;
                list = null;
            }
        }
    }
}
