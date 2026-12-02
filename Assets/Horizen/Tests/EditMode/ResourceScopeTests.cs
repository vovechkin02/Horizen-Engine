using System;
using System.Collections.Generic;
using Horizen.Lifetimes;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Checks ownership, rollback and idempotence independently of Lua.</summary>
    public sealed class ResourceScopeTests
    {
        [Test]
        public void Dispose_ReleasesChildrenAndResourcesInReverseOrder()
        {
            var order = new List<string>();
            var root = new ResourceScope("root");
            root.Track(new Callback(() => order.Add("first")));
            var child = root.CreateChild("child");
            child.Track(new Callback(() => order.Add("child")));
            root.Track(new Callback(() => order.Add("last")));
            root.Dispose();
            root.Dispose();
            child.Dispose();
            Assert.That(order, Is.EqualTo(new[] { "last", "child", "first" }));
            Assert.Throws<ObjectDisposedException>(() => root.CreateChild("closed"));
        }

        [Test]
        public void Dispose_ContinuesAfterFailureAndRespectsDetachedRegistration()
        {
            var released = false;
            var root = new ResourceScope("root");
            root.Track(new Callback(() => released = true));
            root.Track(new Callback(() => throw new InvalidOperationException("failure")));
            root.Track(new Callback(() => Assert.Fail("Detached resource released"))).Dispose();
            Assert.Throws<AggregateException>(() => root.Dispose());
            Assert.That(released, Is.True);
            root.Dispose();
        }

        private sealed class Callback : IDisposable
        {
            private readonly Action action;
            public Callback(Action action) => this.action = action;
            public void Dispose() => action();
        }
    }
}
