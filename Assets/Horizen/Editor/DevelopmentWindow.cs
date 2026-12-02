using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Horizen.Development;
using UnityEditor;
using UnityEngine;

namespace Horizen.Editor
{
    /// <summary>Local Editor controls for explicit coroutine checkpoints and module source reload.</summary>
    internal sealed class DevelopmentWindow : EditorWindow
    {
        private string checkpoint = "update";
        private string module = "optional";
        private TextAsset source;
        private Vector2 scroll;
        private string status;
        private string breakpointSource = "Test";
        private int breakpointLine = 1;
        private string watchSymbols = "";
        private readonly Dictionary<string, SourceWatch> watches = new Dictionary<string, SourceWatch>(StringComparer.Ordinal);

        [MenuItem("Horizen/Development/Runtime Controls")]
        private static void Open() => GetWindow<DevelopmentWindow>("Horizen Runtime");

        private void OnInspectorUpdate()
        {
            if (!DevelopmentControl.Available) watches.Clear();
            else
            {
                foreach (var watch in watches.Values.ToArray())
                {
                    var path = AssetDatabase.GUIDToAssetPath(watch.Guid);
                    if (string.IsNullOrEmpty(path)) continue;
                    var hash = AssetDatabase.GetAssetDependencyHash(path);
                    if (hash == watch.LastAttempt) continue;
                    var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
                    if (asset == null) continue;
                    watch.LastAttempt = hash;
                    Execute(() => DevelopmentControl.Reload(watch.Module, asset.text));
                }
            }
            Repaint();
        }

        private void OnGUI()
        {
            if (!DevelopmentControl.Available)
            {
                EditorGUILayout.HelpBox("Run exactly one offline Horizen game in Play Mode.", MessageType.Info);
                return;
            }
            EditorGUILayout.LabelField("Module reload", EditorStyles.boldLabel);
            module = EditorGUILayout.TextField("Module name", module);
            source = (TextAsset)EditorGUILayout.ObjectField("Replacement Lua source", source, typeof(TextAsset), false);
            using (new EditorGUI.DisabledScope(source == null))
                if (GUILayout.Button("Validate and reload source")) Execute(() => DevelopmentControl.Reload(module, source.text));
            using (new EditorGUI.DisabledScope(source == null))
                if (GUILayout.Button("Watch imported source for changes")) Execute(() =>
                {
                    if (!watches.ContainsKey(module) && watches.Count >= 32) throw new InvalidOperationException("Source watch capacity exceeded.");
                    var guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(source));
                    if (string.IsNullOrEmpty(guid)) throw new InvalidOperationException("Select a project TextAsset.");
                    DevelopmentControl.Reload(module, source.text);
                    watches[module] = new SourceWatch(module, guid, AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(source)));
                });
            foreach (var watch in watches.Values.ToArray())
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(watch.Module, AssetDatabase.GUIDToAssetPath(watch.Guid));
                if (GUILayout.Button("Unwatch", GUILayout.Width(72))) watches.Remove(watch.Module);
                EditorGUILayout.EndHorizontal();
            }
            if (GUILayout.Button("Export diagnostic summary (JSON)")) Execute(() =>
            {
                var path = EditorUtility.SaveFilePanel("Export diagnostic summary", "", "horizen-diagnostics", "json");
                if (!string.IsNullOrEmpty(path)) File.WriteAllText(path, DevelopmentControl.ExportDiagnosticReport(), new System.Text.UTF8Encoding(false));
            });
            if (GUILayout.Button("Export Lua language-server definitions")) Execute(() =>
            {
                var path = EditorUtility.SaveFilePanel("Export LuaLS library", "", "horizen-api", "lua");
                if (!string.IsNullOrEmpty(path)) File.WriteAllText(path, DevelopmentControl.ExportLuaDefinitions());
            });
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Cooperative breakpoints", EditorStyles.boldLabel);
            checkpoint = EditorGUILayout.TextField("Checkpoint name", checkpoint);
            if (GUILayout.Button("Add breakpoint")) Execute(() => DevelopmentControl.SetBreakpoint(checkpoint, true));
            breakpointSource = EditorGUILayout.TextField("Source name", breakpointSource);
            breakpointLine = EditorGUILayout.IntField("Checkpoint line", breakpointLine);
            if (GUILayout.Button("Add source checkpoint")) Execute(() => DevelopmentControl.SetSourceBreakpoint(breakpointSource, breakpointLine, true));
            watchSymbols = EditorGUILayout.TextField("Watch symbols", watchSymbols);
            if (GUILayout.Button("Set watches")) Execute(() => DevelopmentControl.SetWatchNames(watchSymbols.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)));
            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (var item in DevelopmentControl.GetSourceBreakpoints())
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(item.Source + ":" + item.Line);
                if (GUILayout.Button("Remove", GUILayout.Width(70))) Execute(() => DevelopmentControl.SetSourceBreakpoint(item.Source, item.Line, false));
                EditorGUILayout.EndHorizontal();
            }
            foreach (var name in DevelopmentControl.GetBreakpoints())
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(name);
                if (GUILayout.Button("Remove", GUILayout.Width(70))) Execute(() => DevelopmentControl.SetBreakpoint(name, false));
                EditorGUILayout.EndHorizontal();
            }
            foreach (var pause in DevelopmentControl.GetPaused())
            {
                EditorGUILayout.LabelField($"#{pause.Id}: {pause.Name}", EditorStyles.boldLabel);
                EditorGUILayout.LabelField(pause.Source + ":" + pause.Line);
                EditorGUILayout.SelectableLabel(pause.StatePreview, EditorStyles.textArea, GUILayout.MinHeight(60));
                if (!string.IsNullOrEmpty(pause.Watches)) EditorGUILayout.SelectableLabel(pause.Watches, EditorStyles.textArea, GUILayout.MinHeight(60));
                if (!string.IsNullOrEmpty(pause.Stack)) EditorGUILayout.SelectableLabel(pause.Stack, EditorStyles.textArea, GUILayout.MinHeight(60));
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Continue")) Execute(() => DevelopmentControl.Resume(pause.Id));
                if (GUILayout.Button("Next checkpoint")) Execute(() => DevelopmentControl.Resume(pause.Id, true));
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, MessageType.None);
        }

        private sealed class SourceWatch
        {
            internal readonly string Module, Guid;
            internal Hash128 LastAttempt;
            internal SourceWatch(string module, string guid, Hash128 hash) { Module = module; Guid = guid; LastAttempt = hash; }
        }

        private void Execute(Action action)
        {
            try { action(); status = "Command accepted."; }
            catch (Exception exception) { status = exception.Message; }
        }
    }
}
