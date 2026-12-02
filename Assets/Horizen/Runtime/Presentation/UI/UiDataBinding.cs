using System;
using MoonSharp.Interpreter;
using UnityEngine.UIElements;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Presentation.UI
{
    /// <summary>Synchronizes a bounded scalar data path outside native event dispatch.</summary>
    internal sealed class UiDataBinding : IDisposable
    {
        private readonly VisualElement element;
        private readonly DynValue source;
        private readonly string[] path;
        private readonly string property;
        private readonly Action unregister;
        private readonly DataType type;
        private readonly bool twoWay;
        private readonly Script script;
        private Table leaf;
        private DynValue last, pending, applied;
        private bool disposed;

        internal UiDataBinding(VisualElement element, DynValue source, string path, string property, string mode, Script script)
        {
            this.element = element;
            this.source = source;
            this.path = path.Split('.');
            this.property = property;
            this.script = script;
            twoWay = mode == "twoWay";
            if (this.path.Length > 8 || Array.Exists(this.path, key => key.Length == 0 || key.Length > 64)) throw new ScriptRuntimeException("Invalid binding path.");
            if (property != "text" && property != "value" || mode != "oneWay" && mode != "twoWay" || mode == "twoWay" && property != "value") throw new ScriptRuntimeException("Unsupported data binding mode.");
            if (property == "value" && element is BaseVerticalCollectionView) throw new ScriptRuntimeException("Use stable collection selection APIs instead of index bindings.");
            if (element is TextField input && input.isPasswordField) throw new ScriptRuntimeException("Password fields cannot be data-bound.");
            leaf = Resolve();
            last = leaf.Get(this.path[this.path.Length - 1]);
            type = last.Type;
            Validate(last);
            if (property == "text")
            {
                Text(last);
                UiControls.GetText(element);
            }
            else
            {
                var native = UiControls.GetValue(element, script);
                if (native.Type != type) throw new ScriptRuntimeException("Binding data and control value types must match.");
            }
            if (twoWay) unregister = UiControls.Listen(element, "change", value => { if (!disposed) pending = value; }, script);
            try { Apply(last); }
            catch { unregister?.Invoke(); throw; }
        }

        private Table Resolve()
        {
            var current = source;
            for (var i = 0; i < path.Length; i++)
            {
                if (current.Type != DataType.Table || current.Table.MetaTable != null) throw new ScriptRuntimeException("Binding requires plain data tables.");
                if (i == path.Length - 1) return current.Table;
                current = current.Table.Get(path[i]);
            }
            throw new ScriptRuntimeException("Empty binding path.");
        }

        private void Validate(DynValue value)
        {
            if (value.Type != type || type != DataType.String && type != DataType.Boolean && type != DataType.Number ||
                type == DataType.String && value.String.Length > 4096 || type == DataType.Number && (double.IsNaN(value.Number) || double.IsInfinity(value.Number)))
                throw new ScriptRuntimeException("Binding requires an unchanged finite scalar type.");
        }

        private static bool Equal(DynValue left, DynValue right)
        {
            if (left.Type != right.Type) return false;
            return left.Type == DataType.String ? left.String == right.String : left.Type == DataType.Boolean ? left.Boolean == right.Boolean : left.Number == right.Number;
        }

        private void Apply(DynValue value)
        {
            if (property == "text") UiControls.SetText(element, Text(value));
            else UiControls.SetValue(element, value, false);
            applied = ReadNative();
        }

        private DynValue ReadNative() => property == "text" ? DynValue.NewString(UiControls.GetText(element)) : UiControls.GetValue(element, script);

        /// <summary>Data-side changes win over a queued native edit in the same poll.</summary>
        internal void Poll()
        {
            if (disposed) return;
            var currentLeaf = Resolve();
            var key = path[path.Length - 1];
            var current = currentLeaf.Get(key);
            Validate(current);
            if (!ReferenceEquals(leaf, currentLeaf) || !Equal(current, last))
            {
                Apply(current);
                pending = null;
                leaf = currentLeaf;
                last = current;
            }
            else if (pending != null)
            {
                var edit = pending;
                pending = null;
                Validate(edit);
                Apply(edit);
                currentLeaf.Set(key, edit);
                last = edit;
            }
            else if (!Equal(ReadNative(), applied)) Apply(current);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            pending = null;
            unregister?.Invoke();
        }
    }
}
