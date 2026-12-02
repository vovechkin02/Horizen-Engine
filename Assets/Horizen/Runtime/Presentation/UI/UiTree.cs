using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using MoonSharp.Interpreter;
using UnityEngine.UIElements;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Presentation.UI
{
    /// <summary>Validates portable tree rows and binds them to native virtualized UI Toolkit controls.</summary>
    internal static class UiTree
    {
        private static readonly ConditionalWeakTable<TreeView, HashSet<int>> identities = new ConditionalWeakTable<TreeView, HashSet<int>>();

        internal static void SetItems(TreeView tree, Table rows)
        {
            var ids = new HashSet<int>();
            var roots = Parse(rows, ids, 0);
            tree.makeItem = () => new Label();
            tree.bindItem = (element, index) => ((Label)element).text = tree.GetItemDataForIndex<string>(index);
            tree.SetRootItems(roots);
            tree.Rebuild();
            tree.SetSelectionWithoutNotify(Array.Empty<int>());
            identities.Remove(tree);
            identities.Add(tree, ids);
        }

        private static List<TreeViewItemData<string>> Parse(Table rows, HashSet<int> ids, int depth)
        {
            if (depth > 12 || rows.MetaTable != null || rows.Length > 512 || rows.Pairs.Count() != rows.Length)
                throw new ScriptRuntimeException("Expected a bounded dense tree (depth 12, 512 rows total).");
            var result = new List<TreeViewItemData<string>>();
            for (var i = 1; i <= rows.Length; i++)
            {
                var row = Table(rows.Get(i));
                Keys(row, "id", "text", "children");
                var id = Int(row.Get("id"), 1, int.MaxValue);
                if (ids.Count >= 512 || !ids.Add(id)) throw new ScriptRuntimeException("Duplicate tree ID or tree capacity exceeded.");
                var children = row.Get("children");
                result.Add(new TreeViewItemData<string>(id, Text(row.Get("text"), 512), children.IsNil() ? null : Parse(Table(children), ids, depth + 1)));
            }
            return result;
        }

        internal static int Selection(TreeView tree) => tree.selectedIndex < 0 ? 0 : tree.GetIdForIndex(tree.selectedIndex);

        internal static void Select(TreeView tree, DynValue value, bool notify)
        {
            var id = Int(value, 0, int.MaxValue);
            if (id == 0)
            {
                if (notify) tree.ClearSelection(); else tree.SetSelectionWithoutNotify(Array.Empty<int>());
                return;
            }
            RequireId(tree, id);
            if (notify) tree.SetSelectionById(id);
            else tree.SetSelectionByIdWithoutNotify(new[] { id });
        }

        internal static void Expand(TreeView tree, int id, bool expanded)
        {
            RequireId(tree, id);
            if (expanded) tree.ExpandItem(id); else tree.CollapseItem(id);
        }

        private static void RequireId(TreeView tree, int id)
        {
            if (!identities.TryGetValue(tree, out var ids) || !ids.Contains(id)) throw new ScriptRuntimeException("Unknown tree item ID.");
        }
    }
}
