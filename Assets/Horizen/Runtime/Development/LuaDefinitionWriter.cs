using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using MoonSharp.Interpreter;

namespace Horizen.Development
{
    /// <summary>Generates LuaLS declarations from the registered API snapshot, with reviewed types where available.</summary>
    internal static class LuaDefinitionWriter
    {
        private static readonly HashSet<string> keywords = new HashSet<string>("and break do else elseif end false for function goto if in local nil not or repeat return then true until while".Split(' '), StringComparer.Ordinal);
        private static readonly Dictionary<string, Signature> signatures = new Dictionary<string, Signature>(StringComparer.Ordinal)
        {
            ["await"] = new Signature("any", "operation HorizenOperation"),
            ["require"] = new Signature("any", "name string"),
            ["Modules.load"] = new Signature("HorizenOperation", "name string", "scope HorizenScope"),
            ["Modules.follow"] = new Signature("function", "name string", "member string"),
            ["Resources.createScope"] = new Signature("HorizenScope", "name string", "parent HorizenScope"),
            ["Resources.close"] = new Signature("nil", "scope HorizenScope"),
            ["Resources.isClosed"] = new Signature("boolean", "scope HorizenScope"),
            ["Time.wait"] = new Signature("HorizenOperation", "seconds number", "scope HorizenScope"),
            ["Time.waitRealtime"] = new Signature("HorizenOperation", "seconds number", "scope HorizenScope"),
            ["Time.nextFrame"] = new Signature("HorizenOperation", "scope HorizenScope"),
            ["Task.start"] = new Signature("HorizenOperation", "callback function", "scope HorizenScope"),
            ["Task.cancel"] = new Signature("boolean", "operation HorizenOperation"),
            ["Task.status"] = new Signature("string", "operation HorizenOperation"),
            ["Graphics.bindMesh"] = new Signature("HorizenMesh", "entity table", "options HorizenMeshOptions", "scope HorizenScope"),
            ["Graphics.createTexture"] = new Signature("HorizenTexture", "options HorizenTextureOptions", "scope HorizenScope"),
            ["Audio.createBus"] = new Signature("HorizenAudioBus", "name string", "options HorizenBusOptions", "scope HorizenScope"),
            ["Audio.getBus"] = new Signature("HorizenAudioBus|nil", "name string"),
            ["Audio.play"] = new Signature("HorizenOperation", "address string", "options HorizenAudioPlayOptions", "scope HorizenScope"),
            ["UI.createTree"] = new Signature("HorizenDocument", "scope HorizenScope"),
            ["DebugTools.checkpoint"] = new Signature("HorizenOperation", "name string", "state any"),
            ["DebugTools.isAvailable"] = new Signature("boolean"),
            ["Diagnostics.getApiContracts"] = new Signature("table|nil", "moduleName string"),
            ["Diagnostics.getReport"] = new Signature("table"),
            ["Diagnostics.describeHandle"] = new Signature("table", "handle table")
        };

        // LuaLS library declarations are editor tooling only, never loaded into the VM.
        private const string Types = @"---@class HorizenScope
---@class HorizenOperation
---@class HorizenColor
---@field r number
---@field g number
---@field b number
---@field a? number
---@class HorizenMeshOptions
---@field vertices table[]
---@field triangles integer[]
---@field uv? table[]
---@field normals? table[]
---@class HorizenMesh
---@field isAlive fun(self: HorizenMesh): boolean
---@field getVertexCount fun(self: HorizenMesh): integer
---@field getTriangleCount fun(self: HorizenMesh): integer
---@field getBounds fun(self: HorizenMesh): table
---@field updateVertices fun(self: HorizenMesh, vertices: table[])
---@field replaceTopology fun(self: HorizenMesh, options: HorizenMeshOptions)
---@field close fun(self: HorizenMesh)
---@class HorizenTextureOptions
---@field width integer
---@field height integer
---@field color? string|HorizenColor
---@field linear? boolean
---@field filter? 'Point'|'Bilinear'
---@field wrap? 'Clamp'|'Repeat'
---@class HorizenTexture
---@field isAlive fun(self: HorizenTexture): boolean
---@field getWidth fun(self: HorizenTexture): integer
---@field getHeight fun(self: HorizenTexture): integer
---@field getPixel fun(self: HorizenTexture, x: integer, y: integer): HorizenColor
---@field fill fun(self: HorizenTexture, color: string|HorizenColor)
---@field setPixels fun(self: HorizenTexture, x: integer, y: integer, width: integer, height: integer, pixels: (string|HorizenColor)[])
---@field close fun(self: HorizenTexture)
---@class HorizenBusOptions
---@field parent? string
---@field volume? number
---@field muted? boolean
---@class HorizenAudioBus
---@field isAlive fun(self: HorizenAudioBus): boolean
---@field getName fun(self: HorizenAudioBus): string
---@field getVolume fun(self: HorizenAudioBus): number
---@field getEffectiveGain fun(self: HorizenAudioBus): number
---@field getParent fun(self: HorizenAudioBus): HorizenAudioBus|nil
---@field getMuted fun(self: HorizenAudioBus): boolean
---@field setVolume fun(self: HorizenAudioBus, volume: number)
---@field setMuted fun(self: HorizenAudioBus, muted: boolean)
---@field fade fun(self: HorizenAudioBus, volume: number, seconds: number)
---@field close fun(self: HorizenAudioBus)
---@class HorizenAudioPlayOptions
---@field bus? string
---@field volume? number
---@field pitch? number
---@field loop? boolean
---@field spatialBlend? number
---@field position? table
---@field follow? table
---@field minDistance? number
---@field maxDistance? number
---@field mixerGroup? string
---@field priority? integer
---@field startPaused? boolean
---@field ignoreListenerPause? boolean
---@field delay? number
---@field pan? number
---@field doppler? number
---@field spread? number
---@class HorizenTreeRow
---@field id integer
---@field text string
---@field children? HorizenTreeRow[]
---@class HorizenKeyedRow
---@field key string
---@field text string
---@class HorizenElement
---@field bindData fun(self: HorizenElement, data: table, path: string, property: 'text'|'value', mode?: 'oneWay'|'twoWay', scope?: HorizenScope): HorizenElement
---@field unbindData fun(self: HorizenElement)
---@field setRows fun(self: HorizenElement, rows: HorizenKeyedRow[]): HorizenElement
---@field getSelectedKey fun(self: HorizenElement): string|nil
---@field selectKey fun(self: HorizenElement, key: string|nil, notify?: boolean)
---@field add fun(self: HorizenElement, kind: string, options?: table): HorizenElement
---@field find fun(self: HorizenElement, name: string): HorizenElement|nil
---@field setTreeItems fun(self: HorizenElement, items: HorizenTreeRow[])
---@field expandTreeItem fun(self: HorizenElement, id: integer, expanded: boolean)
---@field setRuntimeImage fun(self: HorizenElement, texture: HorizenTexture|table): HorizenElement
---@field applyData fun(self: HorizenElement, data: table, path: string, property: 'text'|'value')
---@field getValue fun(self: HorizenElement): any
---@field setValue fun(self: HorizenElement, value: any, notify?: boolean)
---@field on fun(self: HorizenElement, event: string, callback: function, scope?: HorizenScope): integer
---@class HorizenDocument
---@field root fun(self: HorizenDocument): HorizenElement
---@field find fun(self: HorizenDocument, name: string): HorizenElement|nil
---@field dispose fun(self: HorizenDocument)

";
        internal static string Generate(DynValue snapshot)
        {
            if (snapshot == null || snapshot.Type != DataType.Table) throw new InvalidOperationException("API contracts are not initialized.");
            var text = new StringBuilder("---@meta\n-- Generated from a running Horizen VM. Library only; never require this file.\n-- Unreviewed types are explicitly any. Argument counts are the native contract.\n\n");
            text.Append(Types);
            var initialized = new HashSet<string>(StringComparer.Ordinal);
            foreach (var module in snapshot.Table.Pairs.OrderBy(pair => pair.Key.String, StringComparer.Ordinal))
            {
                if (module.Key.Type != DataType.String || module.Value.Type != DataType.Table) continue;
                var name = module.Key.String;
                if (name != "globals" && !Identifier(name)) continue;
                foreach (var member in module.Value.Table.Pairs.OrderBy(pair => pair.Key.String, StringComparer.Ordinal))
                {
                    if (member.Key.Type != DataType.String || member.Value.Type != DataType.Table) continue;
                    var path = name == "globals" ? member.Key.String : name + "." + member.Key.String;
                    var parts = path.Split('.');
                    if (parts.Any(part => !Identifier(part))) continue;
                    for (var i = 1; i < parts.Length; i++)
                    {
                        var parent = string.Join(".", parts.Take(i));
                        if (initialized.Add(parent)) text.Append(parent).AppendLine(" = {}");
                    }
                    var row = member.Value.Table;
                    var known = row.Get("arityKnown").Type == DataType.Boolean && row.Get("arityKnown").Boolean;
                    if (!known)
                    {
                        text.AppendLine("--- Argument contract unavailable.");
                        text.Append("function ").Append(path).AppendLine("(...) end\n");
                        continue;
                    }
                    var min = (int)row.Get("minArgs").Number; var max = (int)row.Get("maxArgs").Number;
                    if (min < 0 || max < min || max > 64) continue;
                    var typed = signatures.TryGetValue(path, out var signature) && signature.Parameters.Length == max;
                    var args = new List<string>();
                    for (var i = 0; i < max; i++)
                    {
                        var parameter = typed ? signature.Parameters[i].Split(new[] { ' ' }, 2) : new[] { "arg" + (i + 1), "any" };
                        args.Add(parameter[0]);
                        text.Append("---@param ").Append(parameter[0]).Append(i >= min ? "? " : " ").AppendLine(parameter[1]);
                    }
                    text.Append("---@return ").AppendLine(typed ? signature.Return : "any");
                    text.Append("function ").Append(path).Append('(').Append(string.Join(", ", args)).AppendLine(") end\n");
                }
            }
            return text.ToString();
        }
        private static bool Identifier(string name) => !keywords.Contains(name) && Regex.IsMatch(name, @"\A[A-Za-z_][A-Za-z0-9_]*\z");
        private sealed class Signature
        {
            internal readonly string Return;
            internal readonly string[] Parameters;
            internal Signature(string returns, params string[] parameters) { Return = returns; Parameters = parameters; }
        }
    }
}
