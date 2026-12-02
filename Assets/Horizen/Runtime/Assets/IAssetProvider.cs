using System;

namespace Horizen.Assets
{
    /// <summary>A single owned asynchronous provider request. Result is valid until disposal.</summary>
    public interface IAssetRequest : IDisposable
    {
        bool IsDone { get; }
        Exception Error { get; }
        object Result { get; }
    }

    /// <summary>Asset backend boundary for Addressables and deterministic tests.</summary>
    public interface IAssetProvider
    {
        IAssetRequest Load(string address, string type);
        IAssetRequest Instantiate(string address);
        IAssetRequest Locations(string key, string type);
        IAssetRequest LoadLocation(object location);
        IAssetRequest PreloadLabel(string label);
        IAssetRequest DownloadSize(string key);
        IAssetRequest Download(string key);
    }

    /// <summary>Stable key plus opaque provider location.</summary>
    public sealed class AssetLocation
    {
        public string Address { get; }
        public object Native { get; }
        public AssetLocation(string address, object native)
        {
            Address = address;
            Native = native;
        }
    }
}
