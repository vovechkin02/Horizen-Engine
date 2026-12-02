using System;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;

namespace Horizen.Assets
{
    /// <summary>Converts provider requests into scheduler operations and scoped, opaque Lua asset handles.</summary>
    public sealed class AssetService
    {
        private readonly Script script;
        private readonly LuaScheduler scheduler;
        private readonly IAssetProvider provider;
        private readonly double timeout;
        private readonly ConditionalWeakTable<Table, AssetLease> leases = new ConditionalWeakTable<Table, AssetLease>();

        private readonly ResourceScope worldScope;
        private readonly Dictionary<(string Address, string Type), AssetLease> worldAssets = new Dictionary<(string, string), AssetLease>();

        public AssetService(Script script, LuaScheduler scheduler, IAssetProvider provider, double timeout, ResourceScope owner = null)
        {
            this.script = script;
            this.scheduler = scheduler;
            this.provider = provider;
            this.timeout = timeout;
            worldScope = owner?.CreateChild("native-world-assets");
        }

        /// <summary>Retains vendor pool dependencies across VM restarts in a native Unity play session.</summary>
        internal void RetainWorldAsset(AssetLease lease)
        {
            ExecutionPolicy.RequireGlobalMutation("native pool dependency retention");
            if (UnityEngine.Application.isPlaying && provider is AddressablesAssetProvider)
            {
                NativeSessionAssets.Retain(lease);
                return;
            }
            if (worldScope == null || worldScope.IsDisposed) throw new InvalidOperationException("No live world asset scope.");
            var key = (lease.Address, lease.Type);
            if (worldAssets.TryGetValue(key, out var existing))
            {
                if (!ReferenceEquals(existing.Value, lease.Value)) throw new InvalidOperationException("Conflicting world asset identity.");
                return;
            }
            if (worldAssets.Count >= 256) throw new InvalidOperationException("World asset capacity exceeded.");
            lease.TransferTo(worldScope);
            lease.RetainedForNativePool = true;
            worldAssets.Add(key, lease);
        }

        public LuaOperation Load(string address, string type, ResourceScope scope) => Own(address, type, scope, () => provider.Load(address, type));
        public LuaOperation Instantiate(string address, ResourceScope scope) => Own(address, "instance", scope, () => provider.Instantiate(address));
        internal LuaOperation Instantiate(string address, ResourceScope scope, Func<AssetLease, DynValue> convert)
            => Own(address, "instance", scope, () => provider.Instantiate(address), convert);
        public LuaOperation PreloadLabel(string label, ResourceScope scope) => Own(label, "label", scope, () => provider.PreloadLabel(label));
        public LuaOperation Exists(string key, ResourceScope scope) => Query(scope, () => provider.Locations(key, null), value => DynValue.NewBoolean(((AssetLocation[])value).Length > 0));
        public LuaOperation Locations(string key, ResourceScope scope) => Query(scope, () => provider.Locations(key, null), value =>
        {
            var result = new Table(script);
            var locations = (AssetLocation[])value;
            for (var i = 0; i < locations.Length; i++) result.Set(i + 1, DynValue.NewString(locations[i].Address));
            return DynValue.NewTable(result);
        });
        public LuaOperation DownloadSize(string key, ResourceScope scope) => Query(scope, () => provider.DownloadSize(key), value => DynValue.NewNumber(Convert.ToDouble(value)));
        public LuaOperation Download(string key, ResourceScope scope) => Query(scope, () => provider.Download(key), value => DynValue.NewBoolean(true));
        public LuaOperation Source(string address, ResourceScope scope, Action<string> store) => Query(scope, () => provider.Load(address, "text"), value =>
        {
            store((string)value);
            return DynValue.NewString(address);
        });

        public AssetLease Resolve(DynValue handle)
        {
            if (handle.Type != DataType.Table || !leases.TryGetValue(handle.Table, out var lease))
                throw new ScriptRuntimeException("Expected a Horizen asset handle.");
            return lease;
        }

        private LuaOperation Own(string address, string type, ResourceScope scope, Func<IAssetRequest> begin, Func<AssetLease, DynValue> convert = null)
        {
            IAssetRequest request = null;
            var deadline = scheduler.RealTime + timeout;
            return scheduler.CreateOperation(scope, operation =>
            {
                request ??= begin();
                if (!Ready(request, deadline)) return;
                var value = request.Result;
                var lease = new AssetLease(address, type, request, value, scope);
                request = null; // Ownership transferred. The operation no longer releases it.
                try
                {
                    if (type == "instance" && value is UnityEngine.GameObject instance) Horizen.Networking.NetworkAuthority.RequireLocalHierarchy(instance);
                    if (convert != null)
                    {
                        operation.Complete(convert(lease));
                        return;
                    }
                    var handle = new Table(script);
                    handle.Set("address", DynValue.NewString(address));
                    handle.Set("type", DynValue.NewString(type));
                    leases.Add(handle, lease);
                    operation.Complete(DynValue.NewTable(handle));
                }
                catch { lease.Dispose(); throw; }
            }, () => request?.Dispose());
        }

        private LuaOperation Query(ResourceScope scope, Func<IAssetRequest> begin, Func<object, DynValue> convert)
        {
            IAssetRequest request = null;
            var deadline = scheduler.RealTime + timeout;
            return scheduler.CreateOperation(scope, operation =>
            {
                request ??= begin();
                if (Ready(request, deadline)) operation.Complete(convert(request.Result));
            }, () => request?.Dispose());
        }

        private bool Ready(IAssetRequest request, double deadline)
        {
            if (!request.IsDone)
            {
                if (scheduler.RealTime >= deadline) throw new TimeoutException("Asset operation timed out.");
                return false;
            }
            if (request.Error != null) throw request.Error;
            return true;
        }
    }
}
