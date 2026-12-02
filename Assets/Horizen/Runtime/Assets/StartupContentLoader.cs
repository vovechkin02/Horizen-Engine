using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Configuration;
using Horizen.Lifetimes;

namespace Horizen.Assets
{
    /// <summary>Loads entry, labelled script sources and optional asset labels before Lua starts.</summary>
    public sealed class StartupContentLoader : IDisposable
    {
        private readonly IAssetProvider provider;
        private readonly ResourceScope scope;
        private readonly GameManifest manifest;
        private readonly Queue<Step> steps = new Queue<Step>();
        private IAssetRequest request;
        private bool disposed;
        private readonly Dictionary<string, string> sources = new Dictionary<string, string>(StringComparer.Ordinal);
        public IReadOnlyDictionary<string, string> Sources => sources;
        public string EntrySource { get; private set; }
        public bool IsDone { get; private set; }

        public StartupContentLoader(GameManifest manifest, IAssetProvider provider, ResourceScope scope)
        {
            this.manifest = manifest;
            this.provider = provider;
            this.scope = scope;
            if (!string.IsNullOrEmpty(manifest.scripts.moduleLabel))
                steps.Enqueue(new Step(() => provider.Locations(manifest.scripts.moduleLabel, "text"), ExpandModules));
            else EnqueueEntryAndLabels();
        }

        public void Poll()
        {
            if (disposed) throw new ObjectDisposedException(nameof(StartupContentLoader));
            if (IsDone) return;
            if (steps.Count == 0) { IsDone = true; return; }
            var step = steps.Peek();
            request ??= step.Begin();
            if (!request.IsDone) return;
            if (request.Error != null) throw request.Error;
            var value = request.Result;
            step.Apply(value);
            if (step.Retain)
            {
                scope.Track(request);
                request = null;
            }
            else
            {
                var completed = request;
                request = null;
                completed.Dispose();
            }
            steps.Dequeue();
            IsDone = steps.Count == 0;
        }

        private void ExpandModules(object value)
        {
            if (((AssetLocation[])value).Length == 0)
                throw new InvalidOperationException($"No script assets found for label '{manifest.scripts.moduleLabel}'.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var location in ((AssetLocation[])value).OrderBy(item => item.Address, StringComparer.Ordinal))
            {
                if (location.Address == manifest.scripts.entryPoint) continue;
                if (!location.Address.StartsWith(manifest.scripts.modulePrefix, StringComparison.Ordinal))
                    throw new InvalidOperationException($"Label contains a script outside module prefix: '{location.Address}'.");
                if (!seen.Add(location.Address)) throw new InvalidOperationException($"Duplicate module address '{location.Address}'.");
                steps.Enqueue(new Step(() => provider.LoadLocation(location.Native), source => sources.Add(location.Address, (string)source)));
            }
            EnqueueEntryAndLabels();
        }

        private void EnqueueEntryAndLabels()
        {
            steps.Enqueue(new Step(() => provider.Load(manifest.scripts.entryPoint, "text"), value => EntrySource = (string)value));
            foreach (var label in manifest.assets.preloadLabels)
                steps.Enqueue(new Step(() => provider.PreloadLabel(label), value => { }, true));
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            var pending = request;
            request = null;
            steps.Clear();
            pending?.Dispose();
        }

        private sealed class Step
        {
            public readonly Func<IAssetRequest> Begin;
            public readonly Action<object> Apply;
            public readonly bool Retain;
            public Step(Func<IAssetRequest> begin, Action<object> apply, bool retain = false)
            {
                Begin = begin;
                Apply = apply;
                Retain = retain;
            }
        }
    }
}
