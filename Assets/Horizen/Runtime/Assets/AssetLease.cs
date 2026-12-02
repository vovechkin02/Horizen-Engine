using System;
using Horizen.Lifetimes;

namespace Horizen.Assets
{
    /// <summary>Owns a successful native asset or instance request until explicitly released or its scope ends.</summary>
    public sealed class AssetLease : IDisposable
    {
        private IAssetRequest request;
        private ResourceScope.Registration registration;
        private object value;
        internal ResourceScope Owner { get; private set; }
        internal bool RetainedForNativePool { get; set; }
        internal bool EntityOwnedInstance { get; set; }
        public string Address { get; }
        public string Type { get; }
        public bool IsReleased => request == null;
        public object Value => !IsReleased ? value : throw new ObjectDisposedException(Address);

        internal AssetLease(string address, string type, IAssetRequest request, object value, ResourceScope scope)
        {
            Address = address;
            Type = type;
            this.request = request;
            this.value = value;
            registration = scope.Track(this);
            Owner = scope;
        }

        /// <summary>Moves ownership to a new scope without releasing the native request.</summary>
        internal void TransferTo(ResourceScope scope)
        {
            if (IsReleased) throw new ObjectDisposedException(Address);
            if (EntityOwnedInstance) throw new InvalidOperationException("Entity-owned instance cannot be transferred again.");
            if (RetainedForNativePool) throw new InvalidOperationException("Native pool dependency cannot be transferred.");
            ExecutionPolicy.RequireOwnership(Owner);
            var next = scope.Track(this);
            registration.Dispose();
            registration = next;
            Owner = scope;
        }

        internal void ReleaseFromScript()
        {
            ExecutionPolicy.RequireOwnership(Owner);
            if (EntityOwnedInstance && !IsReleased) throw new InvalidOperationException("Release the instance through Entity.destroy.");
            if (RetainedForNativePool && !IsReleased) throw new InvalidOperationException("Native pool dependency cannot be released by script.");
            Dispose();
        }

        public void Dispose()
        {
            if (IsReleased) return;
            var owned = request;
            request = null;
            value = null;
            registration.Dispose();
            registration = null;
            owned.Dispose();
        }
    }
}
