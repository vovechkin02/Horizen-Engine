using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using MoonSharp.Interpreter;

namespace Horizen.Scripting.Modules
{
    /// <summary>Stores script sources by canonical Addressables key with editor-controlled revisions.</summary>
    public sealed class LuaModuleCache
    {
        private readonly Dictionary<string, string> sources = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly string prefix;
        private readonly Dictionary<string, int> revisions = new Dictionary<string, int>(StringComparer.Ordinal);
        public LuaModuleCache(string prefix, IReadOnlyDictionary<string, string> initial = null)
        {
            this.prefix = prefix;
            if (initial != null) foreach (var entry in initial) Store(entry.Key, entry.Value);
        }

        public string Address(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 256 || !Regex.IsMatch(name, @"\A[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*\z"))
                throw new ScriptRuntimeException("Invalid module name; use dotted Lua identifiers.");
            return prefix + name.Replace('.', '/');
        }

        public bool Contains(string address) => sources.ContainsKey(address);

        public void Store(string address, string source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (sources.TryGetValue(address, out var existing) && existing != source)
                throw new InvalidOperationException($"Conflicting source for module '{address}'.");
            sources[address] = source;
            if (!revisions.ContainsKey(address)) revisions.Add(address, 0);
        }

        internal int Revision(string name) => revisions.TryGetValue(Address(name), out var revision) ? revision : 0;

        /// <summary>Replaces a source only after the replacement compiles in the active VM.</summary>
        internal void Replace(Script script, string name, string source)
        {
            var address = Address(name);
            if (!sources.ContainsKey(address)) throw new InvalidOperationException("Load the module before reloading it.");
            if (source == null || source.Length > 4 * 1024 * 1024) throw new ArgumentException("Invalid replacement source.");
            script.LoadString(source, null, address);
            var revision = checked(Revision(name) + 1);
            sources[address] = source;
            revisions[address] = revision;
        }

        public DynValue Compile(Script script, string name)
        {
            var address = Address(name);
            if (!sources.TryGetValue(address, out var source))
                throw new ScriptRuntimeException($"Module '{name}' is not preloaded. Use await(Modules.load(name)).");
            return script.LoadString(source, null, address);
        }
    }
}
