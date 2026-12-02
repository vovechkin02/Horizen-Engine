using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Core;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using UnityEngine;
using UnityEngine.UIElements;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Presentation.UI
{
    /// <summary>Owns native UI Toolkit document trees and defers all Lua callbacks to the game scheduler.</summary>
    internal sealed class UiService : IDisposable
    {
        private readonly PresentationResources resources;
        private readonly IGameLog log;
        private readonly List<Document> documents = new List<Document>();
        private Script Script => resources.Script;
        internal UiService(PresentationResources resources, IGameLog log) { this.resources = resources; this.log = log; }

        internal void Register()
        {
            var ui = resources.Module("UI");
            Bind(ui, "createTree", 0, 1, args => Create(resources.Scope(args, 0).CreateChild("ui-tree"), new VisualElement(), null));
            Bind(ui, "create", 1, 2, args =>
            {
                if (!Application.isPlaying || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    throw new ScriptRuntimeException("An on-screen UI document requires a graphical player.");
                var options = Table(args[0]);
                Keys(options, "panel", "layout", "styles", "sortOrder", "name");
                var requests = new List<(string, string)> { (String(options.Get("panel")), "panelSettings") };
                var hasLayout = !options.Get("layout").IsNil();
                if (hasLayout) requests.Add((String(options.Get("layout")), "visualTree"));
                if (!options.Get("styles").IsNil())
                {
                    var styles = Table(options.Get("styles"));
                    if (styles.MetaTable != null || styles.Length > 8 || styles.Pairs.Count() != styles.Length) throw new ScriptRuntimeException("Expected up to eight stylesheet addresses.");
                    for (var i = 1; i <= styles.Length; i++) requests.Add((String(styles.Get(i)), "styleSheet"));
                }
                var sort = Optional(options, "sortOrder", 0, -1000, 1000);
                var name = options.Get("name").IsNil() ? "Horizen UI" : String(options.Get("name"));
                return resources.Load(resources.Scope(args, 1), "ui-document", requests, (scope, assets) =>
                {
                    if (!(assets[0] is PanelSettings panel) || panel == null) throw new InvalidOperationException("Missing PanelSettings asset.");
                    var host = new GameObject(name);
                    host.SetActive(false);
                    UnityEngine.Object.DontDestroyOnLoad(host);
                    scope.Track(new Cleanup(() => { if (host != null) host.SetActive(false); Destroy(host); }));
                    var document = host.AddComponent<UIDocument>();
                    document.panelSettings = panel;
                    document.sortingOrder = sort;
                    if (hasLayout) document.visualTreeAsset = assets[1] as VisualTreeAsset ?? throw new InvalidOperationException("Missing UXML asset.");
                    host.SetActive(true);
                    var root = document.rootVisualElement ?? throw new InvalidOperationException("Native document root was not created.");
                    for (var i = hasLayout ? 2 : 1; i < assets.Length; i++) root.styleSheets.Add(assets[i] as StyleSheet ?? throw new InvalidOperationException("Missing USS asset."));
                    return Create(scope, root, document);
                });
            });
        }

        private DynValue Create(ResourceScope scope, VisualElement root, UIDocument native)
        {
            try
            {
                if (documents.Count >= 64 || CountTree(root) > 2048) throw new ScriptRuntimeException("UI document capacity exceeded.");
                var document = new Document(this, scope, root, native);
                scope.Track(document);
                documents.Add(document);
                return document.Handle;
            }
            catch { scope.Dispose(); throw; }
        }

        private static int CountTree(VisualElement root)
        {
            var count = 0;
            var nodes = new Stack<VisualElement>(); nodes.Push(root);
            while (nodes.Count > 0)
            {
                var element = nodes.Pop();
                if (++count > 2048) return count;
                for (var i = 0; i < element.hierarchy.childCount; i++) nodes.Push(element.hierarchy[i]);
            }
            return count;
        }

        internal void Poll()
        {
            foreach (var document in documents.ToArray())
            {
                if (!document.Alive) document.Scope.Dispose();
                else document.Poll();
            }
        }
        public void Dispose() { foreach (var document in documents.ToArray()) document.Scope.Dispose(); }

        private sealed class Document : IDisposable
        {
            private readonly UiService service;
            private readonly VisualElement root;
            private readonly UIDocument native;
            private readonly bool attached;
            private readonly Dictionary<VisualElement, Element> elements = new Dictionary<VisualElement, Element>();
            private bool disposed;
            private int bindingCount;
            internal readonly ResourceScope Scope;
            internal readonly DynValue Handle;
            internal bool Alive => !disposed && !Scope.IsDisposed && (!attached || (native != null && native.rootVisualElement == root));
            private Script Script => service.Script;

            internal Document(UiService service, ResourceScope scope, VisualElement root, UIDocument native)
            {
                this.service = service; Scope = scope; this.root = root; this.native = native; attached = native != null;
                var table = new Table(Script); Handle = DynValue.NewTable(table);
                Bind(table, "isAlive", 1, 1, args => DynValue.NewBoolean(args[0].Type == DataType.Table && args[0].Table == table && Alive));
                Method(table, "root", 0, 0, args => Wrap(root).Handle);
                Method(table, "find", 1, 1, args => Find(root, String(args[1])));
                Method(table, "show", 1, 1, args => { root.style.display = Boolean(args[1]) ? DisplayStyle.Flex : DisplayStyle.None; return DynValue.Nil; });
                Method(table, "dispose", 0, 0, args => { Scope.CloseFromScript(); return DynValue.Nil; });
            }
            private void Method(Table table, string name, int min, int max, Func<CallbackArguments, DynValue> callback)
            {
                Bind(table, name, min + 1, max + 1, args =>
                {
                    if (args[0].Type != DataType.Table || args[0].Table != table || !Alive) throw new ScriptRuntimeException("Expected this live UI document.");
                    if (name == "show") ExecutionPolicy.RequireMutation(Scope);
                    if (name == "dispose") ExecutionPolicy.RequireOwnership(Scope);
                    return callback(args);
                });
            }
            internal bool Contains(VisualElement element)
            {
                for (var current = element; current != null; current = current.hierarchy.parent)
                    if (current == root) return true;
                return false;
            }
            private Element Wrap(VisualElement element)
            {
                if (!elements.TryGetValue(element, out var handle)) elements.Add(element, handle = new Element(this, element));
                return handle;
            }
            private DynValue Find(VisualElement parent, string name)
            {
                var pending = new Stack<VisualElement>();
                pending.Push(parent);
                while (pending.Count > 0)
                {
                    var current = pending.Pop();
                    if (current.name == name) return Wrap(current).Handle;
                    if (current is BaseVerticalCollectionView) continue;
                    for (var i = current.hierarchy.childCount - 1; i >= 0; i--) pending.Push(current.hierarchy[i]);
                }
                return DynValue.Nil;
            }
            internal void Poll()
            {
                foreach (var element in elements.Values.ToArray())
                {
                    if (!element.Alive) element.Dispose();
                    else element.Poll();
                }
            }
            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                foreach (var element in elements.Values.ToArray()) element.Dispose();
                root.Clear();
                service.documents.Remove(this);
            }

            private sealed class Element : IDisposable
            {
                private readonly Document document;
                private readonly VisualElement native;
                private readonly ResourceScope scope;
                private readonly Dictionary<int, Subscription> subscriptions = new Dictionary<int, Subscription>();
                private int nextSubscription;
                private int imageRevision;
                private ResourceScope imageScope;
                private ResourceScope listTemplateScope;
                private int listTemplateRevision;
                private bool disposed;
                private UiDataBinding binding;
                private ResourceScope bindingOwner;
                private ResourceScope.Registration bindingRegistration;
                private string[] rowKeys;
                internal readonly DynValue Handle;
                internal bool Alive => !disposed && document.Alive && document.Contains(native);
                private Script Script => document.Script;
                internal Element(Document document, VisualElement native)
                {
                    this.document = document; this.native = native;
                    scope = document.Scope.CreateChild("ui-element");
                    var table = new Table(Script); Handle = DynValue.NewTable(table);
                    Bind(table, "isAlive", 1, 1, a => DynValue.NewBoolean(a[0].Type == DataType.Table && a[0].Table == table && Alive));
                    void Method(string name, int min, int max, Func<CallbackArguments, DynValue> callback) => Bind(table, name, min + 1, max + 1, a =>
                    {
                        if (a[0].Type != DataType.Table || a[0].Table != table || !Alive) throw new ScriptRuntimeException("Expected this live UI element.");
                        if (!name.StartsWith("get", StringComparison.Ordinal) && name != "find" && name != "on" && name != "off")
                            ExecutionPolicy.RequireMutation(scope);
                        return callback(a);
                    });
                    Method("add", 1, 2, a =>
                    {
                        ExecutionPolicy.RequireAllocation(scope);
                        if (native is BaseVerticalCollectionView) throw new ScriptRuntimeException("Use collection data rather than adding row elements.");
                        if (CountTree(document.root) >= 2000) throw new ScriptRuntimeException("UI element capacity exceeded.");
                        var child = UiControls.Create(String(a[1]), a.Count == 3 ? Table(a[2]) : new Table(Script));
                        native.Add(child);
                        if (CountTree(document.root) > 2048) { child.RemoveFromHierarchy(); throw new ScriptRuntimeException("UI element capacity exceeded."); }
                        return document.Wrap(child).Handle;
                    });
                    Method("find", 1, 1, a => document.Find(native, String(a[1])));
                    Method("cloneTemplate", 1, 1, a => CloneTemplate(String(a[1])));
                    Method("setTooltip", 1, 1, a => { native.tooltip = Text(a[1]); return DynValue.Nil; });
                    Method("setFocusable", 1, 1, a => { native.focusable = Boolean(a[1]); return DynValue.Nil; });
                    Method("getChildren", 0, 0, a =>
                    {
                        var children = new Table(Script);
                        var index = 0;
                        if (!(native is BaseVerticalCollectionView)) foreach (var child in native.Children()) children.Set(++index, document.Wrap(child).Handle);
                        return DynValue.NewTable(children);
                    });
                    Method("getName", 0, 0, a => DynValue.NewString(native.name ?? ""));
                    Method("setText", 1, 1, a => { UiControls.SetText(native, Text(a[1])); return DynValue.Nil; });
                    Method("getText", 0, 0, a => DynValue.NewString(UiControls.GetText(native)));
                    Method("setValue", 1, 2, a => { UiControls.SetValue(native, a[1], a.Count == 3 && Boolean(a[2])); return DynValue.Nil; });
                    Method("getValue", 0, 0, a => UiControls.GetValue(native, Script));
                    Method("bindData", 3, 5, a =>
                    {
                        ExecutionPolicy.RequireOwnership(scope);
                        var owner = document.service.resources.Scope(a, 5);
                        ExecutionPolicy.RequireOwnership(owner);
                        if (binding == null && document.bindingCount >= 128) throw new ScriptRuntimeException("Document binding capacity exceeded.");
                        var next = new UiDataBinding(native, a[1], Text(a[2], 256), String(a[3]), a.Count >= 5 && !a[4].IsNil() ? String(a[4]) : "oneWay", Script);
                        ClearBinding();
                        binding = next; bindingOwner = owner; document.bindingCount++;
                        try { bindingRegistration = owner.TrackDependency(new Cleanup(() => { if (binding == next) ClearBinding(); })); }
                        catch { ClearBinding(); throw; }
                        return Handle;
                    });
                    Method("unbindData", 0, 0, a => { ClearBinding(); return DynValue.Nil; });
                    Method("getSelectedKey", 0, 0, a =>
                    {
                        if (!(native is ListView list) || rowKeys == null) throw new ScriptRuntimeException("Expected a keyed list.");
                        return list.selectedIndex < 0 || list.selectedIndex >= rowKeys.Length ? DynValue.Nil : DynValue.NewString(rowKeys[list.selectedIndex]);
                    });
                    Method("selectKey", 1, 2, a =>
                    {
                        if (!(native is ListView list) || rowKeys == null) throw new ScriptRuntimeException("Expected a keyed list.");
                        var index = a[1].IsNil() ? -1 : Array.IndexOf(rowKeys, Text(a[1], 128));
                        if (index < 0 && !a[1].IsNil()) throw new ScriptRuntimeException("Unknown list key.");
                        UiControls.SetValue(list, DynValue.NewNumber(index + 1), a.Count == 3 && Boolean(a[2]));
                        return DynValue.Nil;
                    });
                    Method("setRows", 1, 1, a => SetRows(Table(a[1])));
                    Method("setChoices", 1, 1, a =>
                    {
                        UiControls.SetChoices(native, Table(a[1]));
                        rowKeys = null;
                        ++listTemplateRevision;
                        listTemplateScope?.Dispose(); listTemplateScope = null;
                        return DynValue.Nil;
                    });
                    Method("setTreeItems", 1, 1, a =>
                    {
                        if (!(native is TreeView tree)) throw new ScriptRuntimeException("Expected a TreeView.");
                        UiTree.SetItems(tree, Table(a[1])); return DynValue.Nil;
                    });
                    Method("expandTreeItem", 2, 2, a =>
                    {
                        if (!(native is TreeView tree)) throw new ScriptRuntimeException("Expected a TreeView.");
                        UiTree.Expand(tree, Int(a[1], 1, int.MaxValue), Boolean(a[2])); return DynValue.Nil;
                    });
                    Method("applyData", 3, 3, a =>
                    {
                        // Explicit one-way refresh, not arbitrary expressions or CLR property paths.
                        var current = a[1];
                        var path = Text(a[2], 256).Split('.');
                        if (path.Length > 8) throw new ScriptRuntimeException("Data path is too deep.");
                        foreach (var key in path)
                        {
                            if (string.IsNullOrEmpty(key) || current.Type != DataType.Table || current.Table.MetaTable != null)
                                throw new ScriptRuntimeException("Expected a plain data path.");
                            current = current.Table.Get(key);
                        }
                        var property = String(a[3]);
                        if (property == "text") UiControls.SetText(native, Text(current));
                        else if (property == "value") UiControls.SetValue(native, current, false);
                        else throw new ScriptRuntimeException("Data property must be text or value.");
                        return DynValue.Nil;
                    });
                    Method("setRuntimeImage", 1, 1, a => SetRuntimeImage(a[1]));
                    Method("setListTemplate", 2, 2, a => SetListTemplate(String(a[1]), String(a[2])));
                    Method("setStyle", 1, 1, a => { UiStyle.Apply(native, Table(a[1])); return DynValue.Nil; });
                    Method("addClass", 1, 1, a => { native.AddToClassList(String(a[1])); return DynValue.Nil; });
                    Method("removeClass", 1, 1, a => { native.RemoveFromClassList(String(a[1])); return DynValue.Nil; });
                    Method("setPicking", 1, 1, a => { native.pickingMode = Boolean(a[1]) ? PickingMode.Position : PickingMode.Ignore; return DynValue.Nil; });
                    Method("setEnabled", 1, 1, a => { native.SetEnabled(Boolean(a[1])); return DynValue.Nil; });
                    Method("show", 1, 1, a => { native.style.display = Boolean(a[1]) ? DisplayStyle.Flex : DisplayStyle.None; return DynValue.Nil; });
                    Method("focus", 0, 0, a => { native.Focus(); return DynValue.Nil; });
                    Method("blur", 0, 0, a => { native.Blur(); return DynValue.Nil; });
                    Method("getBounds", 0, 0, a =>
                    {
                        var rect = native.worldBound; var result = new Table(Script);
                        result.Set("x", DynValue.NewNumber(rect.x)); result.Set("y", DynValue.NewNumber(rect.y)); result.Set("width", DynValue.NewNumber(rect.width)); result.Set("height", DynValue.NewNumber(rect.height)); return DynValue.NewTable(result);
                    });
                    Method("on", 2, 3, a => Subscribe(String(a[1]), a[2], document.service.resources.Scope(a, 3)));
                    Method("off", 1, 1, a =>
                    {
                        var id = Int(a[1], 1, int.MaxValue);
                        if (!subscriptions.TryGetValue(id, out var subscription)) return DynValue.False;
                        subscription.Dispose(); subscriptions.Remove(id); return DynValue.True;
                    });
                    Method("loadImage", 1, 2, a => LoadImage(String(a[1]), a.Count == 3 ? String(a[2]) : "texture"));
                    Method("remove", 0, 0, a =>
                    {
                        ExecutionPolicy.RequireOwnership(scope);
                        if (native == document.root) throw new ScriptRuntimeException("Dispose the document instead of removing its root.");
                        native.RemoveFromHierarchy(); document.Poll(); return DynValue.Nil;
                    });
                }
                /// <summary>Refreshes native list rows by stable key, preserving selection across reordered data.</summary>
                private DynValue SetRows(Table rows)
                {
                    if (!(native is ListView list) || rows.MetaTable != null || rows.Length > 512 || rows.Pairs.Count() != rows.Length) throw new ScriptRuntimeException("Expected a keyed list with up to 512 rows.");
                    var keys = new string[rows.Length]; var labels = new List<string>(); var seen = new HashSet<string>(StringComparer.Ordinal);
                    for (var i = 0; i < keys.Length; i++)
                    {
                        var row = Table(rows.Get(i + 1)); Keys(row, "key", "text");
                        keys[i] = Text(row.Get("key"), 128);
                        if (string.IsNullOrWhiteSpace(keys[i]) || !seen.Add(keys[i])) throw new ScriptRuntimeException("Invalid or duplicate list row key.");
                        labels.Add(Text(row.Get("text"), 512));
                    }
                    var selected = rowKeys != null && list.selectedIndex >= 0 && list.selectedIndex < rowKeys.Length ? rowKeys[list.selectedIndex] : null;
                    ++listTemplateRevision;
                    listTemplateScope?.Dispose(); listTemplateScope = null;
                    list.makeItem = () => new Label();
                    list.bindItem = (row, index) => ((Label)row).text = labels[index];
                    list.itemsSource = labels;
                    rowKeys = keys;
                    list.Rebuild();
                    var next = selected == null ? -1 : Array.IndexOf(keys, selected);
                    list.SetSelectionWithoutNotify(next < 0 ? Array.Empty<int>() : new[] { next });
                    return Handle;
                }

                private void ClearBinding()
                {
                    if (binding == null) return;
                    bindingRegistration?.Dispose(); bindingRegistration = null;
                    binding.Dispose(); binding = null; bindingOwner = null; document.bindingCount--;
                }

                /// <summary>Uses an authored row template while retaining native list virtualization.</summary>
                private DynValue SetListTemplate(string address, string labelName)
                {
                    if (!(native is ListView list) || list.itemsSource == null) throw new ScriptRuntimeException("Expected a ListView with choices.");
                    var revision = ++listTemplateRevision;
                    return document.service.resources.Load(scope, "ui-list-template", new[] { (address, "visualTree") }, (loaded, assets) =>
                    {
                        if (!Alive || revision != listTemplateRevision || !(assets[0] is VisualTreeAsset template)) throw new InvalidOperationException("List template unavailable or superseded.");
                        var probe = template.Instantiate();
                        if (CountTree(probe) > 16 || probe.Q<Label>(labelName) == null) throw new ScriptRuntimeException("List row must contain a named Label and at most 16 elements.");
                        var old = listTemplateScope;
                        list.makeItem = () => template.Instantiate();
                        list.bindItem = (row, index) => row.Q<Label>(labelName).text = list.itemsSource[index] as string ?? "";
                        list.Rebuild();
                        listTemplateScope = loaded; old?.Dispose();
                        loaded.Track(new Cleanup(() =>
                        {
                            if (listTemplateScope != loaded) return;
                            listTemplateScope = null;
                            list.makeItem = () => new Label();
                            list.bindItem = (row, index) => ((Label)row).text = list.itemsSource[index] as string ?? "";
                            if (Alive) list.Rebuild();
                        }));
                        return Handle;
                    });
                }
                /// <summary>Clones an authored UXML template, retaining its lease for the clone's lifetime.</summary>
                private DynValue CloneTemplate(string address)
                {
                    if (native is BaseVerticalCollectionView) throw new ScriptRuntimeException("Use collection row configuration instead.");
                    return document.service.resources.Load(scope, "ui-template", new[] { (address, "visualTree") }, (loaded, assets) =>
                    {
                        if (!Alive || !(assets[0] is VisualTreeAsset template)) throw new InvalidOperationException("Invalid template target or asset.");
                        var clone = template.Instantiate();
                        if (CountTree(document.root) + CountTree(clone) > 2048) throw new InvalidOperationException("UI element capacity exceeded.");
                        native.Add(clone);
                        loaded.Track(new Cleanup(() => clone.RemoveFromHierarchy()));
                        var handle = document.Wrap(clone);
                        handle.scope.Track(new Cleanup(loaded.Dispose));
                        return handle.Handle;
                    });
                }
                private DynValue SetRuntimeImage(DynValue handle)
                {
                    if (!(native is Image image)) throw new ScriptRuntimeException("Expected an Image.");
                    var loaded = scope.CreateChild("ui-runtime-image");
                    try
                    {
                        var texture = document.service.resources.Textures.Attach(handle, loaded);
                        ++imageRevision;
                        image.sprite = null; image.image = texture;
                        var old = imageScope; imageScope = loaded;
                        loaded.Track(new Cleanup(() =>
                        {
                            if (imageScope == loaded) { if (image.image == texture) image.image = null; imageScope = null; }
                        }));
                        old?.Dispose();
                        return Handle;
                    }
                    catch { loaded.Dispose(); throw; }
                }

                private DynValue LoadImage(string address, string type)
                {
                    if (!(native is Image image) || (type != "texture" && type != "sprite")) throw new ScriptRuntimeException("Expected an Image and texture or sprite type.");
                    var revision = ++imageRevision;
                    return document.service.resources.Load(scope, "ui-image", new[] { (address, type) }, (loaded, assets) =>
                    {
                        if (!Alive || revision != imageRevision) throw new InvalidOperationException("Image request superseded.");
                        if (type == "texture" && assets[0] is Texture texture) { image.sprite = null; image.image = texture; }
                        else if (type == "sprite" && assets[0] is Sprite sprite) { image.image = null; image.sprite = sprite; }
                        else throw new InvalidOperationException("Invalid image asset.");
                        var old = imageScope; imageScope = loaded; old?.Dispose();
                        loaded.Track(new Cleanup(() => { if (imageScope == loaded) { image.image = null; image.sprite = null; imageScope = null; } }));
                        return Handle;
                    });
                }
                private DynValue Subscribe(string name, DynValue callback, ResourceScope ownerScope)
                {
                    if (callback.Type != DataType.Function || subscriptions.Count >= 32) throw new ScriptRuntimeException("Expected a Lua event function and available subscription capacity.");
                    var id = checked(++nextSubscription);
                    var subscription = new Subscription(this, callback, name, id, ownerScope);
                    subscriptions.Add(id, subscription);
                    return DynValue.NewNumber(id);
                }
                internal void Poll()
                {
                    if (binding != null)
                    {
                        if (!bindingOwner.CanExecuteScript || bindingOwner.AllocationsClosed || !scope.CanExecuteScript || scope.AllocationsClosed) ClearBinding();
                        else try { binding.Poll(); }
                        catch (Exception error) { ClearBinding(); document.service.log.Warning("UI data binding stopped: " + error.Message); }
                    }
                    foreach (var subscription in subscriptions.Values.ToArray()) subscription.Poll();
                }
                public void Dispose()
                {
                    if (disposed) return;
                    disposed = true;
                    ClearBinding();
                    foreach (var subscription in subscriptions.Values.ToArray()) subscription.Dispose();
                    subscriptions.Clear(); scope.Dispose(); document.elements.Remove(native);
                }

                private sealed class Subscription : IDisposable
                {
                    private readonly Element owner;
                    private readonly DynValue callback;
                    private readonly ResourceScope scope;
                    private readonly Action unregister;
                    private readonly int id;
                    private ResourceScope.Registration callerRegistration;
                    private readonly Queue<DynValue> queue = new Queue<DynValue>();
                    private LuaOperation job;
                    private ResourceScope jobScope;
                    private double deadline;
                    private bool disposed;
                    internal Subscription(Element owner, DynValue callback, string name, int id, ResourceScope caller)
                    {
                        this.owner = owner; this.callback = callback; this.id = id;
                        scope = owner.scope.CreateChild("ui-event:" + name);
                        scope.IsolateScriptFailures = true;
                        scope.ScriptExecutionGuard = () => caller.CanExecuteScript && owner.Alive;
                        try { unregister = UiControls.Listen(owner.native, name, value =>
                        {
                            if (disposed || !scope.CanExecuteScript || queue.Count >= 16 || value.Type == DataType.String && value.String.Length > 4096) return;
                            var payload = new Table(owner.Script); payload.Set("type", DynValue.NewString(name)); payload.Set("element", owner.Handle); payload.Set("value", value);
                            queue.Enqueue(DynValue.NewTable(payload));
                        }, owner.Script); callerRegistration = caller.Track(this); }
                        catch { unregister?.Invoke(); scope.Dispose(); throw; }
                    }
                    internal void Poll()
                    {
                        if (disposed) return;
                        var scheduler = owner.document.service.resources.Scheduler;
                        if (job != null)
                        {
                            if (!job.IsDone && scheduler.RealTime >= deadline) job.Dispose();
                            if (!job.IsDone) return;
                            if (job.Error != null) owner.document.service.log.Warning("UI callback: " + job.Error);
                            jobScope?.Dispose(); jobScope = null; job = null;
                        }
                        if (queue.Count == 0) return;
                        try
                        {
                            jobScope = scope.CreateChild("ui-callback");
                            job = scheduler.Start(callback, jobScope, false, queue.Dequeue());
                            deadline = scheduler.RealTime + 30;
                        }
                        catch (Exception ex) { jobScope?.Dispose(); jobScope = null; owner.document.service.log.Warning("UI callback: " + ex.Message); }
                    }
                    public void Dispose()
                    {
                        if (disposed) return;
                        disposed = true; callerRegistration?.Dispose(); unregister?.Invoke(); queue.Clear(); scope.Dispose(); owner.subscriptions.Remove(id);
                    }
                }
            }
        }
    }
}
