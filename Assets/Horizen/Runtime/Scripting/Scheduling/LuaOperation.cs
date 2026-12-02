using System;
using System.Collections.Generic;
using Horizen.Lifetimes;
using MoonSharp.Interpreter;

namespace Horizen.Scripting.Scheduling
{
    /// <summary>One engine-owned asynchronous result; completion and cancellation are idempotent.</summary>
    public sealed class LuaOperation : IDisposable
    {
        internal ResourceScope Owner { get; }
        private Action<LuaOperation> poll;
        private Action cleanup;
        private HashSet<LuaOperation> children;
        private Action<LuaOperation> finished;
        internal bool Cancelled { get; private set; }
        private ResourceScope.Registration registration;
        public bool IsDone { get; private set; }
        public string Error { get; private set; }
        public DynValue Result { get; private set; } = DynValue.Nil;

        internal LuaOperation(ResourceScope scope, Action<LuaOperation> poll, Action cleanup)
        {
            Owner = scope ?? throw new ArgumentNullException(nameof(scope));
            this.poll = poll;
            this.cleanup = cleanup;
            registration = scope.Track(this);
        }

        /// <summary>Links pending work started by this operation; success leaves deliberate background work scoped.</summary>
        internal void Adopt(LuaOperation child)
        {
            if (IsDone || child.IsDone) return;
            (children ??= new HashSet<LuaOperation>()).Add(child);
            child.finished += Forget;
        }

        private void Forget(LuaOperation child)
        {
            child.finished -= Forget;
            children?.Remove(child);
        }

        internal void Poll()
        {
            if (IsDone) return;
            try { poll?.Invoke(this); }
            catch (Exception exception) { Fail(exception); }
        }

        /// <summary>Checks the operation lifetime before a service publishes candidate state.</summary>
        internal void RequireCommit()
        {
            if (IsDone || !Owner.CanExecuteScript || Owner.AllocationsClosed)
                throw new OperationCanceledException("Operation authority ended before publication.");
        }

        public void Complete(DynValue result)
        {
            if (IsDone) return;
            try
            {
                if (!Owner.CanExecuteScript || Owner.AllocationsClosed) { Dispose(); return; }
            }
            catch (Exception exception) { Fail(exception); return; }
            Result = result ?? DynValue.Nil;
            Finish();
        }

        public void Fail(Exception exception)
        {
            if (IsDone) return;
            Error = exception is InterpreterException lua && !string.IsNullOrEmpty(lua.DecoratedMessage)
                ? lua.DecoratedMessage : exception.Message;
            Finish();
        }

        public void Dispose()
        {
            if (IsDone) return;
            Cancelled = true;
            Fail(new OperationCanceledException("Operation cancelled."));
        }

        private void Finish()
        {
            IsDone = true;
            poll = null;
            registration.Dispose();
            registration = null;
            var release = cleanup;
            cleanup = null;
            try { release?.Invoke(); }
            catch (Exception exception) { Error ??= exception.Message; }
            finally
            {
                if (children != null)
                {
                    foreach (var child in new List<LuaOperation>(children))
                    {
                        Forget(child);
                        if (Error != null) child.Dispose();
                    }
                    children = null;
                }
                var notify = finished;
                finished = null;
                notify?.Invoke(this);
            }
        }
    }
}
