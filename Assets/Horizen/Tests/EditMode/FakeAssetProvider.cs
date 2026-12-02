using System;
using System.Collections.Generic;
using Horizen.Assets;

namespace Horizen.Tests
{
    /// <summary>Manual, deterministic completion and release tracking without an Addressables catalog.</summary>
    internal sealed class FakeAssetProvider : IAssetProvider
    {
        public readonly Dictionary<string, object> Content = new Dictionary<string, object>();
        public readonly Dictionary<string, AssetLocation[]> Labels = new Dictionary<string, AssetLocation[]>();
        public readonly List<Request> Requests = new List<Request>();
        public bool AutoComplete = true;
        public int Releases { get; private set; }

        public IAssetRequest Load(string address, string type) => Content.TryGetValue(address, out var value)
            ? New(address, value) : New(address, null, new InvalidOperationException("Missing asset: " + address));
        public IAssetRequest Instantiate(string address) => Load(address, "instance");
        public IAssetRequest Locations(string key, string type) => New(key,
            Labels.TryGetValue(key, out var entries) ? entries : Content.ContainsKey(key)
                ? new[] { new AssetLocation(key, key) } : Array.Empty<AssetLocation>());
        public IAssetRequest LoadLocation(object location) => Load((string)location, "text");
        public IAssetRequest PreloadLabel(string label) => New(label, new object());
        public IAssetRequest DownloadSize(string key) => New(key, 1024L);
        public IAssetRequest Download(string key) => New(key, null);

        private Request New(string key, object result, Exception error = null)
        {
            var request = new Request(key, result, error, AutoComplete, () => Releases++);
            Requests.Add(request);
            return request;
        }

        internal sealed class Request : IAssetRequest
        {
            private readonly Action release;
            public readonly string Key;
            public bool IsDone { get; set; }
            public Exception Error { get; }
            public object Result { get; }
            public bool Released { get; private set; }
            public Request(string key, object result, Exception error, bool done, Action release)
            {
                Key = key;
                Result = result;
                Error = error;
                IsDone = done;
                this.release = release;
            }
            public void Dispose()
            {
                if (Released) throw new InvalidOperationException("Double release: " + Key);
                Released = true;
                release();
            }
        }
    }
}
