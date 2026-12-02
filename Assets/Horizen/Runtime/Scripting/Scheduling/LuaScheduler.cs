using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Horizen.Lifetimes;
using MoonSharp.Interpreter;

namespace Horizen.Scripting.Scheduling
{
    /// <summary>Cooperative, main-thread scheduler. No thread pool or blocking waits.</summary>
    public sealed class LuaScheduler : IDisposable
    {
        private readonly Script script;
        private readonly int ownerThread = Thread.CurrentThread.ManagedThreadId;
        private readonly int instructionBudget;
        private readonly ConditionalWeakTable<Table, LuaOperation> tokens = new ConditionalWeakTable<Table, LuaOperation>();
        private readonly List<LuaOperation> pending = new List<LuaOperation>();
        private readonly List<Job> jobs = new List<Job>();
        private bool disposed;
        private bool quiescing;
        private LuaOperation currentOperation;
        private bool pumping;
        public long Frame { get; private set; }
        public long FixedFrame { get; private set; }
        public double GameTime { get; private set; }
        public double RealTime { get; private set; }
        public ResourceScope CurrentScope { get; private set; }
        public string FatalError { get; private set; }
        public int PendingCount => pending.Count + jobs.Count;
        internal int ActiveOperationCount
        {
            get { var count = 0; foreach (var operation in pending) if (!operation.IsDone) count++; return count; }
        }
        internal int ActiveJobCount
        {
            get { var count = 0; foreach (var job in jobs) if (!job.Completion.IsDone) count++; return count; }
        }

        public LuaScheduler(Script script, int instructionBudget)
        {
            this.script = script;
            this.instructionBudget = instructionBudget;
        }

        public LuaOperation CreateOperation(ResourceScope scope, Action<LuaOperation> poll, Action cleanup = null)
        {
            EnsureAccess();
            RequireWork(scope);
            if (pending.Count >= 1024) throw new ScriptRuntimeException("Too many pending operations.");
            var operation = new LuaOperation(scope, poll, cleanup);
            currentOperation?.Adopt(operation);
            pending.Add(operation);
            return operation;
        }

        public DynValue Token(LuaOperation operation)
        {
            var token = new Table(script);
            tokens.Add(token, operation);
            return DynValue.NewTable(token);
        }

        public LuaOperation Resolve(DynValue token)
        {
            if (token.Type != DataType.Table || !tokens.TryGetValue(token.Table, out var operation))
                throw new ScriptRuntimeException("Expected a Horizen operation or task handle.");
            return operation;
        }

        public LuaOperation Start(DynValue function, ResourceScope scope, bool immediate, params DynValue[] arguments)
        {
            EnsureAccess();
            RequireWork(scope);
            if (function.Type != DataType.Function) throw new ScriptRuntimeException("Expected a Lua function.");
            if (jobs.Count >= 256) throw new ScriptRuntimeException("Too many Lua tasks.");
            var coroutine = script.CreateCoroutine(function).Coroutine;
            coroutine.AutoYieldCounter = instructionBudget;
            var completion = new LuaOperation(scope, null, null);
            var job = new Job(coroutine, completion, scope, arguments);
            currentOperation?.Adopt(completion);
            jobs.Add(job);
            if (immediate) Resume(job);
            return completion;
        }

        public void TickUpdate(double delta, double realDelta)
        {
            EnsureAccess();
            if (disposed || quiescing) return;
            if (double.IsNaN(delta) || double.IsInfinity(delta) || double.IsNaN(realDelta) || double.IsInfinity(realDelta))
                throw new ArgumentException("Scheduler deltas must be finite.");
            Frame++;
            GameTime += Math.Max(0, delta);
            RealTime += Math.Max(0, realDelta);
            Pump(false);
        }

        public void TickFixed()
        {
            EnsureAccess();
            if (disposed || quiescing) return;
            FixedFrame++;
            Pump(true);
        }

        public LuaOperation Wait(ResourceScope scope, double seconds, bool realtime)
        {
            if (seconds < 0 || double.IsInfinity(seconds) || double.IsNaN(seconds))
                throw new ScriptRuntimeException("Wait duration must be finite and nonnegative.");
            var target = (realtime ? RealTime : GameTime) + seconds;
            var frame = Frame + 1;
            return CreateOperation(scope, operation =>
            {
                if (Frame >= frame && (realtime ? RealTime : GameTime) >= target) operation.Complete(DynValue.Nil);
            });
        }

        public LuaOperation NextFrame(ResourceScope scope, bool fixedStep)
        {
            var target = (fixedStep ? FixedFrame : Frame) + 1;
            return CreateOperation(scope, operation =>
            {
                if ((fixedStep ? FixedFrame : Frame) >= target) operation.Complete(DynValue.Nil);
            });
        }

        public LuaOperation Combine(ResourceScope scope, IReadOnlyList<LuaOperation> operations, bool any)
        {
            if (any && operations.Count == 0) throw new ScriptRuntimeException("Task.any requires at least one operation.");
            return CreateOperation(scope, result =>
            {
                var values = new Table(script);
                var allReady = true;
                for (var i = 0; i < operations.Count; i++)
                {
                    var operation = operations[i];
                    if (!operation.IsDone)
                    {
                        allReady = false;
                        continue;
                    }
                    if (operation.Error != null) { result.Fail(new InvalidOperationException(operation.Error)); return; }
                    if (any)
                    {
                        values.Set("index", DynValue.NewNumber(i + 1));
                        values.Set("value", operation.Result);
                        result.Complete(DynValue.NewTable(values));
                        return;
                    }
                    values.Set(i + 1, operation.Result);
                }
                if (!any && allReady)
                {
                    values.Set("count", DynValue.NewNumber(operations.Count));
                    result.Complete(DynValue.NewTable(values));
                }
            });
        }

        private void Pump(bool fixedStep)
        {
            if (pumping) throw new InvalidOperationException("Scheduler cannot be reentered.");
            pumping = true;
            try
            {
                var count = pending.Count;
                for (var i = 0; i < count; i++)
                {
                    var operation = pending[i];
                    if (operation.IsDone) continue;
                    try
                    {
                        if (!operation.Owner.CanExecuteScript) operation.Dispose();
                        else
                        {
                            var previous = currentOperation;
                            currentOperation = operation;
                            try { RunScoped(operation.Owner, operation.Poll); }
                            finally { currentOperation = previous; }
                        }
                    }
                    catch (Exception exception) { operation.Fail(exception); }
                }
                pending.RemoveAll(operation => operation.IsDone);
                count = jobs.Count;
                for (var i = 0; i < count && FatalError == null; i++)
                {
                    var job = jobs[i];
                    if (job.Completion.IsDone) continue;
                    // Check waiting jobs too; an uncompleted external wait must not extend revoked authority.
                    try { if (!job.Scope.CanExecuteScript) { job.Completion.Dispose(); continue; } }
                    catch (Exception exception) { job.Completion.Fail(exception); continue; }
                    // Fresh tasks begin on Update; waiting tasks resume at the phase that resolves their operation.
                    if (job.Waiting == null ? !fixedStep : job.Waiting.IsDone) Resume(job);
                }
                jobs.RemoveAll(job => job.Completion.IsDone);
            }
            finally { pumping = false; }
        }

        private void Resume(Job job)
        {
            var previousScope = CurrentScope;
            var previousOperation = currentOperation;
            CurrentScope = job.Scope;
            currentOperation = job.Completion;
            using var policy = ExecutionPolicy.Enter(job.Scope);
            try
            {
                if (!job.Scope.CanExecuteScript) { job.Completion.Dispose(); return; }
                var args = job.Arguments;
                if (job.Waiting != null)
                {
                    var error = job.Waiting.Error;
                    args = new[] { DynValue.NewBoolean(error == null), error == null ? job.Waiting.Result : DynValue.NewString(error) };
                }
                job.Arguments = Array.Empty<DynValue>();
                job.Waiting = null;
                var result = job.Coroutine.Resume(args);
                if (job.Coroutine.State == CoroutineState.Dead) job.Completion.Complete(result);
                else if (job.Coroutine.State == CoroutineState.ForceSuspended)
                {
                    var error = $"Lua instruction budget exceeded ({instructionBudget}).";
                    if (!job.Scope.HasIsolatedScriptFailures) FatalError = error;
                    job.Completion.Fail(new InvalidOperationException(error));
                }
                else job.Waiting = Resolve(result);
            }
            catch (Exception exception) { job.Completion.Fail(exception); }
            finally { CurrentScope = previousScope; currentOperation = previousOperation; }
        }

        /// <summary>Propagates callback ownership to operations started by entity and event callbacks.</summary>
        internal void RunScoped(ResourceScope scope, Action action)
        {
            EnsureAccess();
            var previous = CurrentScope;
            CurrentScope = scope;
            using var policy = ExecutionPolicy.Enter(scope);
            try { action(); }
            finally { CurrentScope = previous; }
        }

        private void RequireWork(ResourceScope scope)
        {
            if (disposed || quiescing) throw new ObjectDisposedException(nameof(LuaScheduler), "Scheduler is shutting down.");
            ExecutionPolicy.RequireAllocation(scope);
        }

        /// <summary>Cancels all existing work and closes admission before service teardown.</summary>
        internal void Quiesce()
        {
            EnsureAccess();
            if (quiescing) return;
            quiescing = true;
            foreach (var job in jobs.ToArray()) job.Completion.Dispose();
            foreach (var operation in pending.ToArray()) operation.Dispose();
        }

        private void EnsureAccess()
        {
            if (Thread.CurrentThread.ManagedThreadId != ownerThread)
                throw new InvalidOperationException("Scheduler must run on its owning thread.");
        }

        public void Dispose()
        {
            EnsureAccess();
            if (disposed) return;
            Quiesce();
            disposed = true;
            jobs.Clear();
            pending.Clear();
        }

        private sealed class Job
        {
            public readonly Coroutine Coroutine;
            public readonly LuaOperation Completion;
            public readonly ResourceScope Scope;
            public DynValue[] Arguments;
            public LuaOperation Waiting;
            public Job(Coroutine coroutine, LuaOperation completion, ResourceScope scope, DynValue[] arguments)
            {
                Coroutine = coroutine;
                Completion = completion;
                Scope = scope;
                Arguments = arguments;
            }
        }
    }
}
