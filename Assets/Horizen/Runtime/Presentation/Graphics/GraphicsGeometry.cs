using System;
using System.Collections.Generic;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Networking;
using MoonSharp.Interpreter;
using UnityEngine;
using UnityEngine.Rendering;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Presentation.Graphics
{
    /// <summary>Owns procedural meshes, camera render targets and trusted compute workloads.</summary>
    internal sealed class GraphicsGeometry : IDisposable
    {
        private readonly PresentationResources resources;
        private readonly EntityService entities;
        private readonly HashSet<ResourceScope> scopes = new HashSet<ResourceScope>();
        private readonly HashSet<MeshFilter> meshes = new HashSet<MeshFilter>();
        private readonly HashSet<Camera> targets = new HashSet<Camera>();
        private readonly Dictionary<ResourceScope, Func<bool>> validity = new Dictionary<ResourceScope, Func<bool>>();
        private long targetPixels;
        private Script Script => resources.Script;

        internal GraphicsGeometry(PresentationResources resources, EntityService entities)
        {
            this.resources = resources;
            this.entities = entities;
        }

        internal void Register(Table graphics)
        {
            Bind(graphics, "bindMesh", 2, 3, a => BindMesh(entities.Resolve(a[0]), Table(a[1]), resources.Scope(a, 2)));
            Bind(graphics, "bindRenderTarget", 2, 3, a => BindTarget(entities.Resolve(a[0]), Table(a[1]), resources.Scope(a, 2)));
            Bind(graphics, "openCompute", 2, 3, a => OpenCompute(String(a[0]), Table(a[1]), resources.Scope(a, 2)));
        }

        private void Own(ResourceScope scope)
        {
            if (scopes.Count >= 64) throw new ScriptRuntimeException("Graphics resource capacity exceeded.");
            scopes.Add(scope);
            scope.Track(new Cleanup(() => { scopes.Remove(scope); validity.Remove(scope); }));
        }

        private static void Local(EntityRecord entity)
        {
            if (!entity.Alive || !entity.Owned) throw new ScriptRuntimeException("Expected an owned local entity.");
            NetworkAuthority.RequireScriptMutation(entity);
            if (entity.Object.GetComponentInParent<Opsive.UltimateCharacterController.Character.UltimateCharacterLocomotion>(true) != null)
                throw new ScriptRuntimeException("Cannot replace character geometry or camera targets.");
        }

        private static Table Dense(DynValue value, int min, int max)
        {
            var table = Table(value);
            if (table.MetaTable != null || table.Length < min || table.Length > max || System.Linq.Enumerable.Count(table.Pairs) != table.Length)
                throw new ScriptRuntimeException("Expected a bounded dense array.");
            return table;
        }

        private static Vector3[] Vectors(Table table)
        {
            var result = new Vector3[table.Length];
            for (var i = 0; i < result.Length; i++)
            {
                var value = Table(table.Get(i + 1)); Keys(value, "x", "y", "z");
                result[i] = new Vector3(Range(value.Get("x"), -100000, 100000), Range(value.Get("y"), -100000, 100000), Range(value.Get("z"), -100000, 100000));
            }
            return result;
        }

        /// <summary>Creates one private triangle mesh; indices in the Lua array are one-based.</summary>
        private DynValue BindMesh(EntityRecord entity, Table options, ResourceScope owner)
        {
            Local(entity);
            var filter = entity.Object.GetComponent<MeshFilter>();
            if (filter == null || meshes.Contains(filter)) throw new ScriptRuntimeException("Expected an unbound MeshFilter on the entity root.");
            var scope = owner.CreateChild("procedural-mesh");
            try
            {
                Own(scope);
                var mesh = BuildMesh(options);
                scope.Track(new Cleanup(() => Destroy(mesh)));
                var original = filter.sharedMesh;
                var registration = entity.Scope.TrackDependency(new Cleanup(scope.Dispose));
                scope.Track(new Cleanup(() => { registration.Dispose(); meshes.Remove(filter); if (filter != null && filter.sharedMesh == mesh) filter.sharedMesh = original; }));
                meshes.Add(filter); filter.sharedMesh = mesh;
                return Handle(scope, () => entity.Alive && filter != null && filter.sharedMesh == mesh && !NetworkAuthority.IsNetworked(entity.Object), (method) =>
                {
                    method("getVertexCount", 0, 0, a => DynValue.NewNumber(mesh.vertexCount));
                    method("getTriangleCount", 0, 0, a => DynValue.NewNumber(mesh.GetIndexCount(0) / 3));
                    method("getBounds", 0, 0, a => Vector(Script, mesh.bounds.size));
                    method("replaceTopology", 1, 1, a =>
                    {
                        Local(entity);
                        foreach (var collider in entity.Object.GetComponentsInChildren<MeshCollider>(true))
                            if (collider.sharedMesh == mesh) throw new ScriptRuntimeException("Cannot replace a mesh shared with a native collider.");
                        var candidate = BuildMesh(Table(a[1]));
                        var old = mesh;
                        try { filter.sharedMesh = candidate; mesh = candidate; }
                        catch { Destroy(candidate); throw; }
                        Destroy(old);
                        return DynValue.Nil;
                    });
                    method("updateVertices", 1, 1, a =>
                    {
                        Local(entity);
                        var next = Vectors(Dense(a[1], mesh.vertexCount, mesh.vertexCount));
                        mesh.vertices = next;
                        mesh.RecalculateNormals(); mesh.RecalculateBounds();
                        return DynValue.Nil;
                    });
                });
            }
            catch { scope.Dispose(); throw; }
        }

        /// <summary>Validates the complete geometry before publishing a private native mesh.</summary>
        private static Mesh BuildMesh(Table options)
        {
            Keys(options, "vertices", "triangles", "uv", "normals");
            var vertices = Vectors(Dense(options.Get("vertices"), 3, 8192));
            var indices = Dense(options.Get("triangles"), 3, 49152);
            if (indices.Length % 3 != 0) throw new ScriptRuntimeException("Triangle index count must be divisible by three.");
            var triangles = new int[indices.Length];
            for (var i = 0; i < triangles.Length; i++) triangles[i] = Int(indices.Get(i + 1), 1, vertices.Length) - 1;
            Vector2[] uv = null;
            if (!options.Get("uv").IsNil())
            {
                var values = Dense(options.Get("uv"), vertices.Length, vertices.Length);
                uv = new Vector2[vertices.Length];
                for (var i = 0; i < uv.Length; i++)
                {
                    var value = Table(values.Get(i + 1)); Keys(value, "x", "y");
                    uv[i] = new Vector2(Range(value.Get("x"), -1000, 1000), Range(value.Get("y"), -1000, 1000));
                }
            }
            var normals = options.Get("normals").IsNil() ? null : Vectors(Dense(options.Get("normals"), vertices.Length, vertices.Length));
            var mesh = new Mesh { name = "Horizen Procedural Mesh", hideFlags = HideFlags.DontSave };
            try
            {
                mesh.vertices = vertices; mesh.triangles = triangles;
                if (uv != null) mesh.uv = uv;
                if (normals != null) mesh.normals = normals; else mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                return mesh;
            }
            catch { Destroy(mesh); throw; }
        }

        /// <summary>Creates an exclusive private camera target; does not change shared camera assets.</summary>
        private DynValue BindTarget(EntityRecord entity, Table options, ResourceScope owner)
        {
            Local(entity);
            Keys(options, "width", "height", "hdr", "depth", "samples");
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) throw new ScriptRuntimeException("Render targets require a graphics device.");
            var camera = entity.Object.GetComponent<Camera>();
            if (camera == null || targets.Contains(camera) || targets.Count >= 8) throw new ScriptRuntimeException("Expected an unbound Camera on the entity root.");
            var width = Int(options.Get("width"), 1, Math.Min(2048, SystemInfo.maxTextureSize));
            var height = Int(options.Get("height"), 1, Math.Min(2048, SystemInfo.maxTextureSize));
            var format = OptionalBool(options, "hdr", false) ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32;
            var depth = options.Get("depth").IsNil() ? 24 : Int(options.Get("depth"), 0, 24);
            if (depth != 0 && depth != 16 && depth != 24) throw new ScriptRuntimeException("Depth must be 0, 16 or 24.");
            var samples = options.Get("samples").IsNil() ? 1 : Int(options.Get("samples"), 1, 4);
            if (samples != 1 && samples != 2 && samples != 4 || !SystemInfo.SupportsRenderTextureFormat(format)) throw new ScriptRuntimeException("Unsupported render texture configuration.");
            var pixels = (long)width * height * samples;
            if (targetPixels + pixels > 16777216) throw new ScriptRuntimeException("Render target pixel budget exceeded.");
            var scope = owner.CreateChild("camera-target");
            try
            {
                Own(scope);
                targetPixels += pixels; scope.Track(new Cleanup(() => targetPixels -= pixels));
                var target = new RenderTexture(width, height, depth, format) { name = "Horizen Camera Target", antiAliasing = samples, hideFlags = HideFlags.DontSave };
                scope.Track(new Cleanup(() => { if (target != null) target.Release(); Destroy(target); }));
                if (!target.Create()) throw new ScriptRuntimeException("Native render texture creation failed.");
                var original = camera.targetTexture;
                var registration = entity.Scope.TrackDependency(new Cleanup(scope.Dispose));
                scope.Track(new Cleanup(() => { registration.Dispose(); targets.Remove(camera); if (camera != null && camera.targetTexture == target) camera.targetTexture = original; }));
                targets.Add(camera); camera.targetTexture = target;
                var handle = Handle(scope, () => entity.Alive && camera != null && camera.targetTexture == target && target.IsCreated() && !NetworkAuthority.IsNetworked(entity.Object), method =>
                {
                    method("getWidth", 0, 0, a => DynValue.NewNumber(target.width));
                    method("getHeight", 0, 0, a => DynValue.NewNumber(target.height));
                    method("isHdr", 0, 0, a => DynValue.NewBoolean(format == RenderTextureFormat.ARGBHalf));
                });
                resources.Textures.Add(handle, target, scope);
                return handle;
            }
            catch { scope.Dispose(); throw; }
        }

        /// <summary>Runs trusted authored compute kernels with one bounded structured float buffer.</summary>
        private DynValue OpenCompute(string address, Table options, ResourceScope owner)
        {
            Keys(options, "kernel", "buffer", "count");
            if (!SystemInfo.supportsComputeShaders) throw new ScriptRuntimeException("Compute shaders are unsupported.");
            var kernelName = String(options.Get("kernel")); var bufferName = String(options.Get("buffer"));
            var count = Int(options.Get("count"), 1, 65536);
            return resources.Load(owner, "compute-kernel", new[] { (address, "computeShader") }, (scope, assets) =>
            {
                Own(scope);
                var shader = UnityEngine.Object.Instantiate(assets[0] as ComputeShader ?? throw new InvalidOperationException("Expected ComputeShader."));
                scope.Track(new Cleanup(() => Destroy(shader)));
                var kernel = shader.FindKernel(kernelName);
                shader.GetKernelThreadGroupSizes(kernel, out var x, out var y, out var z);
                if (x == 0 || y != 1 || z != 1) throw new ScriptRuntimeException("Only one-dimensional kernels are supported.");
                var buffer = new ComputeBuffer(count, sizeof(float));
                AsyncGPUReadbackRequest? pendingRead = null;
                scope.Track(new Cleanup(() =>
                {
                    try { if (pendingRead.HasValue && !pendingRead.Value.done) pendingRead.Value.WaitForCompletion(); }
                    finally { buffer.Dispose(); }
                }));
                buffer.SetData(new float[count]); shader.SetBuffer(kernel, bufferName, buffer);
                var lastDispatch = -1;
                return Handle(scope, () => shader != null && buffer.IsValid(), method =>
                {
                    method("write", 1, 1, a =>
                    {
                        if (pendingRead.HasValue) throw new ScriptRuntimeException("Compute readback is pending.");
                        var values = Dense(a[1], count, count); var data = new float[count];
                        for (var i = 0; i < count; i++) data[i] = Number(values.Get(i + 1));
                        buffer.SetData(data); return DynValue.Nil;
                    });
                    method("dispatch", 0, 0, a =>
                    {
                        if (pendingRead.HasValue) throw new ScriptRuntimeException("Compute readback is pending.");
                        // Require an exact multiple; authored kernels must respect buffer bounds.
                        if (count % (long)x != 0 || count / (long)x > 65535 || lastDispatch == Time.frameCount) throw new ScriptRuntimeException("Invalid dispatch size or already dispatched this frame.");
                        shader.Dispatch(kernel, (int)(count / (long)x), 1, 1); lastDispatch = Time.frameCount; return DynValue.Nil;
                    });
                    method("readAsync", 0, 0, a =>
                    {
                        if (!SystemInfo.supportsAsyncGPUReadback || pendingRead.HasValue) throw new ScriptRuntimeException("Async readback unavailable or already pending.");
                        float[] result = null;
                        string failure = null;
                        var completed = false;
                        var cancelled = false;
                        var operation = resources.Scheduler.CreateOperation(scope, op =>
                        {
                            if (!completed) return;
                            if (failure != null) throw new ScriptRuntimeException(failure);
                            var values = new Table(Script);
                            for (var i = 0; i < result.Length; i++) values.Set(i + 1, DynValue.NewNumber(result[i]));
                            op.Complete(DynValue.NewTable(values));
                        }, () =>
                        {
                            cancelled = true;
                            // Do not release or overwrite the GPU buffer until the native request completes.
                            if (completed) pendingRead = null;
                        });
                        try
                        {
                            pendingRead = AsyncGPUReadback.Request(buffer, request =>
                            {
                                try
                                {
                                    if (cancelled) return;
                                    if (request.hasError) throw new InvalidOperationException("GPU readback failed.");
                                    var data = request.GetData<float>();
                                    result = new float[count];
                                    for (var i = 0; i < count; i++)
                                    {
                                        var value = data[i];
                                        if (float.IsNaN(value) || float.IsInfinity(value)) throw new InvalidOperationException("Compute output contains nonfinite data.");
                                        result[i] = value;
                                    }
                                }
                                catch (Exception error) { failure = error.Message; }
                                finally { completed = true; if (cancelled) pendingRead = null; }
                            });
                        }
                        catch { operation.Dispose(); pendingRead = null; throw; }
                        return resources.Scheduler.Token(operation);
                    });
                    method("read", 0, 0, a =>
                    {
                        if (pendingRead.HasValue) throw new ScriptRuntimeException("Compute readback is pending.");
                        var data = new float[count]; buffer.GetData(data); var values = new Table(Script);
                        for (var i = 0; i < count; i++)
                        {
                            if (float.IsNaN(data[i]) || float.IsInfinity(data[i])) throw new ScriptRuntimeException("Compute output contains nonfinite data.");
                            values.Set(i + 1, DynValue.NewNumber(data[i]));
                        }
                        return DynValue.NewTable(values);
                    });
                });
            });
        }

        private delegate void MethodBinder(string name, int min, int max, Func<CallbackArguments, DynValue> call);
        private DynValue Handle(ResourceScope scope, Func<bool> valid, Action<MethodBinder> configure)
        {
            validity.Add(scope, valid);
            var table = new Table(Script);
            bool Alive() => !scope.IsDisposed && valid();
            bool Matches(CallbackArguments a) => a[0].Type == DataType.Table && a[0].Table == table;
            Bind(table, "isAlive", 1, 1, a => DynValue.NewBoolean(Matches(a) && Alive()));
            Bind(table, "close", 1, 1, a => { if (!Matches(a)) throw new ScriptRuntimeException("Invalid graphics handle."); scope.CloseFromScript(); return DynValue.Nil; });
            configure((name, min, max, call) => Bind(table, name, min + 1, max + 1, a =>
            {
                if (!Matches(a) || !Alive()) throw new ScriptRuntimeException("Invalid graphics handle.");
                if (!name.StartsWith("get", StringComparison.Ordinal) && !name.StartsWith("is", StringComparison.Ordinal) && name != "read") ExecutionPolicy.RequireMutation(scope);
                return call(a);
            }));
            return DynValue.NewTable(table);
        }
        internal void Poll()
        {
            foreach (var entry in new List<KeyValuePair<ResourceScope, Func<bool>>>(validity))
                if (!entry.Key.IsDisposed && !entry.Value()) entry.Key.Dispose();
        }
        public void Dispose()
        {
            foreach (var scope in new List<ResourceScope>(scopes)) scope.Dispose();
        }
    }
}
