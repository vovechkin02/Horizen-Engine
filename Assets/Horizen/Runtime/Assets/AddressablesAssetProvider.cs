using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using Object = UnityEngine.Object;

namespace Horizen.Assets
{
    /// <summary>Starts and releases native Addressables operations on the Unity main thread.</summary>
    public sealed class AddressablesAssetProvider : IAssetProvider
    {
        public IAssetRequest Load(string address, string type) => type switch
        {
            "behaviorGraph" => Wrap(Addressables.LoadAssetAsync<Unity.Behavior.BehaviorGraph>(address)),
            "behaviorEventChannel" => Wrap(Addressables.LoadAssetAsync<Unity.Behavior.EventChannelBase>(address)),
            "statePreset" => Wrap(Addressables.LoadAssetAsync<Opsive.Shared.StateSystem.PersistablePreset>(address)),
            "characterTemplate" => Wrap(Addressables.LoadAssetAsync<Horizen.Characters.CharacterTemplate>(address)),
            "inputActions" => Wrap(Addressables.LoadAssetAsync<UnityEngine.InputSystem.InputActionAsset>(address)),
            "physicsMaterial" => Wrap(Addressables.LoadAssetAsync<PhysicsMaterial>(address)),
            "itemDefinition" => Wrap(Addressables.LoadAssetAsync<Opsive.UltimateCharacterController.Inventory.ItemType>(address)),
            "itemCollection" => Wrap(Addressables.LoadAssetAsync<Opsive.UltimateCharacterController.Inventory.ItemCollection>(address)),
            "itemSetRule" => Wrap(Addressables.LoadAssetAsync<Opsive.UltimateCharacterController.Inventory.ItemSetRuleBase>(address)),
            "text" => Wrap(Addressables.LoadAssetAsync<TextAsset>(address), value => value.text),
            "prefab" => Wrap(Addressables.LoadAssetAsync<GameObject>(address)),
            "computeShader" => Wrap(Addressables.LoadAssetAsync<ComputeShader>(address)),
            "texture" => Wrap(Addressables.LoadAssetAsync<Texture>(address)),
            "sprite" => Wrap(Addressables.LoadAssetAsync<Sprite>(address)),
            "panelSettings" => Wrap(Addressables.LoadAssetAsync<UnityEngine.UIElements.PanelSettings>(address)),
            "visualTree" => Wrap(Addressables.LoadAssetAsync<UnityEngine.UIElements.VisualTreeAsset>(address)),
            "styleSheet" => Wrap(Addressables.LoadAssetAsync<UnityEngine.UIElements.StyleSheet>(address)),
            "audioMixer" => Wrap(Addressables.LoadAssetAsync<UnityEngine.Audio.AudioMixer>(address)),
            "audioMixerGroup" => Wrap(Addressables.LoadAssetAsync<UnityEngine.Audio.AudioMixerGroup>(address)),
            "audio" => Wrap(Addressables.LoadAssetAsync<AudioClip>(address)),
            "material" => Wrap(Addressables.LoadAssetAsync<Material>(address)),
            "animationClip" => Wrap(Addressables.LoadAssetAsync<AnimationClip>(address)),
            "avatarMask" => Wrap(Addressables.LoadAssetAsync<AvatarMask>(address)),
            "avatar" => Wrap(Addressables.LoadAssetAsync<Avatar>(address)),
            "playableAsset" => Wrap(Addressables.LoadAssetAsync<UnityEngine.Playables.PlayableAsset>(address)),
            "animatorController" => Wrap(Addressables.LoadAssetAsync<RuntimeAnimatorController>(address)),
            "scriptableObject" => Wrap(Addressables.LoadAssetAsync<ScriptableObject>(address)),
            "object" => Wrap(Addressables.LoadAssetAsync<Object>(address)),
            _ => throw new ArgumentException($"Unsupported asset type '{type}'.")
        };

        public IAssetRequest Instantiate(string address) => new ValidatedInstanceRequest(address);

        public IAssetRequest Locations(string key, string type) => Wrap(
            Addressables.LoadResourceLocationsAsync(key, type == "text" ? typeof(TextAsset) : null),
            values => values.Select(value => new AssetLocation(value.PrimaryKey, value)).ToArray());

        public IAssetRequest LoadLocation(object location) => Wrap(
            Addressables.LoadAssetAsync<TextAsset>((IResourceLocation)location), value => value.text);

        public IAssetRequest PreloadLabel(string label) => Wrap(
            Addressables.LoadAssetsAsync<Object>(label, null, false));

        public IAssetRequest DownloadSize(string key) => Wrap(Addressables.GetDownloadSizeAsync(key));
        public IAssetRequest Download(string key) => new UntypedRequest(Addressables.DownloadDependenciesAsync(key, false));

        private static IAssetRequest Wrap<T>(AsyncOperationHandle<T> handle, Func<T, object> convert = null)
            => new Request<T>(handle, convert ?? (value => value), value => Addressables.Release(value));

        private static void ReleaseInstance(AsyncOperationHandle<GameObject> handle)
        {
            if (!handle.IsValid()) return;
            // A cancelled instantiate may still create an object later. Release exactly once after completion.
            if (!handle.IsDone)
            {
                handle.Completed += ReleaseInstance;
                return;
            }
            if (handle.Status == AsyncOperationStatus.Succeeded && handle.Result != null)
            {
                Addressables.ReleaseInstance(handle);
            }
            else Addressables.Release(handle);
        }

        /// <summary>Checks the actual prefab before invoking Addressables.InstantiateAsync.</summary>
        private sealed class ValidatedInstanceRequest : IAssetRequest
        {
            private readonly string address;
            private AsyncOperationHandle<GameObject> prefab;
            private AsyncOperationHandle<GameObject> instance;
            private Exception failure;
            private bool started;
            private bool disposed;

            internal ValidatedInstanceRequest(string address)
            {
                this.address = address;
                prefab = Addressables.LoadAssetAsync<GameObject>(address);
            }

            public bool IsDone
            {
                get
                {
                    if (failure != null) return true;
                    if (!started)
                    {
                        if (!prefab.IsDone) return false;
                        try
                        {
                            if (prefab.Status != AsyncOperationStatus.Succeeded || prefab.Result == null)
                                throw prefab.OperationException ?? new InvalidOperationException("Prefab load failed.");
                            Horizen.Networking.NetworkAuthority.RequireLocalHierarchy(prefab.Result);
                            instance = Addressables.InstantiateAsync(address, trackHandle: false);
                            started = true;
                        }
                        catch (Exception exception) { failure = exception; return true; }
                        finally { if (prefab.IsValid()) Addressables.Release(prefab); prefab = default; }
                    }
                    return instance.IsDone;
                }
            }
            public Exception Error => failure ?? (started && instance.Status != AsyncOperationStatus.Succeeded ? instance.OperationException ?? new InvalidOperationException("Prefab instantiation failed.") : null);
            public object Result => instance.Result;
            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                if (prefab.IsValid()) Addressables.Release(prefab);
                if (started && instance.IsValid()) ReleaseInstance(instance);
                prefab = default; instance = default;
            }
        }

        private sealed class Request<T> : IAssetRequest
        {
            private AsyncOperationHandle<T> handle;
            private readonly Func<T, object> convert;
            private readonly Action<AsyncOperationHandle<T>> release;
            private bool disposed;
            public Request(AsyncOperationHandle<T> handle, Func<T, object> convert, Action<AsyncOperationHandle<T>> release)
            {
                this.handle = handle;
                this.convert = convert;
                this.release = release;
            }
            public bool IsDone => handle.IsDone;
            public Exception Error => handle.Status == AsyncOperationStatus.Succeeded ? null :
                handle.OperationException ?? new InvalidOperationException("Addressables request failed.");
            public object Result => convert(handle.Result);
            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                if (handle.IsValid()) release(handle);
                handle = default;
            }
        }

        private sealed class UntypedRequest : IAssetRequest
        {
            private AsyncOperationHandle handle;
            public UntypedRequest(AsyncOperationHandle handle) => this.handle = handle;
            public bool IsDone => handle.IsDone;
            public Exception Error => handle.Status == AsyncOperationStatus.Succeeded ? null :
                handle.OperationException ?? new InvalidOperationException("Addressables download failed.");
            public object Result => null;
            public void Dispose()
            {
                if (handle.IsValid()) Addressables.Release(handle);
                handle = default;
            }
        }
    }
}
