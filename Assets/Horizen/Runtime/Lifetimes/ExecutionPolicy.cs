using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using MoonSharp.Interpreter;

namespace Horizen.Lifetimes
{
    /// <summary>Central ownership and global lifecycle policy for scoped Lua execution.</summary>
    internal static class ExecutionPolicy
    {
        [ThreadStatic] private static Frame current;
        private static readonly ConditionalWeakTable<Table, Dictionary<string, GlobalPermission>> globals = new ConditionalWeakTable<Table, Dictionary<string, GlobalPermission>>();

        internal static IDisposable Enter(ResourceScope scope)
        {
            var frame = new Frame(scope, current);
            current = frame;
            return frame;
        }

        /// <summary>All enclosing restrictions apply, even during nested native callbacks.</summary>
        internal static void RequireOwnership(ResourceScope target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            for (var frame = current; frame != null; frame = frame.Previous)
                if (!frame.Scope.AllowsScope(target))
                    throw new ScriptRuntimeException("Restricted callback cannot access resources outside its invocation lifetime.");
        }

        /// <summary>Checks a live writable scope without conflating mutation with teardown.</summary>
        internal static void RequireMutation(ResourceScope target)
        {
            RequireOwnership(target);
            if (!target.CanExecuteScript || target.AllocationsClosed)
                throw new ScriptRuntimeException("Resource mutation authority has ended.");
            for (var frame = current; frame != null; frame = frame.Previous)
                if (!frame.Scope.CanExecuteScript || frame.Scope.AllocationsClosed)
                    throw new ScriptRuntimeException("Callback mutation authority has ended.");
        }

        internal static void RequireAllocation(ResourceScope target)
        {
            RequireOwnership(target);
            target.RequireAllocations();
            if (!target.CanExecuteScript) throw new ScriptRuntimeException("Target resource authority has ended.");
            for (var frame = current; frame != null; frame = frame.Previous)
                if (!frame.Scope.CanExecuteScript || frame.Scope.AllocationsClosed)
                    throw new ScriptRuntimeException("Callback authority or allocation lifetime has ended.");
        }

        /// <summary>Server gameplay remains available to explicitly registered server RPC handlers, not generic AI invocations.</summary>
        internal static void RequireServerGameplay(string name)
        {
            for (var frame = current; frame != null; frame = frame.Previous)
                if (!frame.Scope.CanExecuteScript || frame.Scope.AllocationsClosed || !frame.Scope.AllowsServerGameplay)
                    throw new ScriptRuntimeException("Server gameplay permission required: " + name);
        }

        internal static bool Restricted
        {
            get
            {
                for (var frame = current; frame != null; frame = frame.Previous)
                    if (frame.Scope.HasRestrictedScopeAccess) return true;
                return false;
            }
        }

        internal static void RequireGlobalMutation(string name, bool allowDuringShutdown = false)
        {
            if (Restricted) throw new ScriptRuntimeException("Global lifecycle permission required: " + name);
            if (!allowDuringShutdown)
                for (var frame = current; frame != null; frame = frame.Previous)
                    if (frame.Scope.AllocationsClosed || !frame.Scope.CanExecuteScript) throw new ScriptRuntimeException("Game is shutting down: " + name);
        }

        /// <summary>Checks the original table and member, so cached function aliases cannot evade policy.</summary>
        internal static void CheckBinding(Table table, string name)
        {
            for (var frame = current; frame != null; frame = frame.Previous)
                if (frame.Scope.HasRestrictedScopeAccess && !frame.Scope.CanExecuteScript)
                    throw new ScriptRuntimeException("Restricted callback authority has expired.");
            if (globals.TryGetValue(table, out var members) && members.TryGetValue(name, out var permission))
                RequireGlobalMutation(permission.Name, permission.AllowDuringShutdown);
        }

        internal static bool TryDescribe(Table table, string name, out bool allowDuringShutdown)
        {
            allowDuringShutdown = false;
            if (!globals.TryGetValue(table, out var members) || !members.TryGetValue(name, out var permission)) return false;
            allowDuringShutdown = permission.AllowDuringShutdown;
            return true;
        }

        /// <summary>Registers explicit global mutations separately from gameplay commands and queries.</summary>
        internal static void Install(Script script)
        {
            Mark(script, "Application", false, "quit", "setTargetFrameRate");
            Mark(script, "Time", false, "setScale");
            Mark(script, "Scenes", false, "load", "unload", "activate", "transition");
            Mark(script, "GameStates", false, "register", "unregister", "set", "clear", "pause", "resume", "dispatch");
            Mark(script, "GameModes", false, "register", "unregister", "start", "finish", "pause", "resume", "dispatch");
            Mark(script, "Network", false, "configure", "initialize", "registerPrefab", "startHost", "startServer", "startClient", "stop", "spawn", "despawn", "disconnectClient", "changeOwnership", "removeOwnership");
            Mark(script, "Network.Auth", false, "signInAnonymously", "signOut");
            Mark(script, "Network.Rooms", false, "create", "createOrJoin", "join", "joinByCode", "reconnect", "find", "leave", "delete", "refresh", "setProperty", "update", "setPlayerProperty", "kick", "quickJoin");
            Mark(script, "Network.Matchmaking", false, "quickJoin", "search", "cancel");
            Mark(script, "Network.Scenes", false, "configure", "load", "unload", "transition", "cleanup");
            Mark(script, "Network.Admission", false, "configure", "disable", "configureCloud", "configureSigned", "configureSignedFromEnvironment", "connectFromEnvironment", "setCloudTicket", "issue", "revokeIdentity");
            Mark(script, "Network.RPC", false, "register", "unregister");
            Mark(script, "Network.Messages", false, "register", "unregister");
            Mark(script, "Network.Recipes", false, "spawn", "getSimulation", "capture", "captureWorld", "restoreWorld", "addItem", "removeInstance", "setModel", "despawn", "reserveIdentity", "reclaim", "releaseIdentity");
            Mark(script, "Network.Characters", false, "spawn");
            Mark(script, "Network.Loot", false, "spawn");
            Mark(script, "Events", false, "emit");
            Mark(script, "Network.Control", false, "assign", "revoke", "configurePrediction", "configureHistory", "queryHistory", "enableReconnect", "attachCamera", "detachCamera", "move", "input", "request");
            Mark(script, "Screen", false, "requestHdr", "setHdrTonemapping", "setResolution");
            Mark(script, "Cursor", false, "set");
            Mark(script, "Graphics", false, "setQuality", "setEnvironment", "openVolume");
            Mark(script, "Audio", false, "stopAll", "setMasterVolume", "setPaused");
            Mark(script, "Character", false, "setControllerMode");
            Mark(script, "Camera", false, "setActive", "possess", "release", "setLayout", "clearLayout", "possessLocal", "releaseLocal");
            Mark(script, "Input", false, "joinLocal");
            Mark(script, "Behavior", false, "replace");
            Mark(script, "Deathmatch", false, "configure", "start", "stop", "close", "join", "leave", "addSpawn", "registerResource", "unregisterResource", "bindScoreboard", "restoreCheckpoint", "checkpoint", "emitNoise");
            Mark(script, "Localization", false, "register", "load", "remove", "setLocale", "setFallback");
            Mark(script, "Settings", false, "define", "set", "reset", "load", "import");
            // Final synchronous saves are permitted during orderly shutdown, but not inside restricted invocations.
            Mark(script, "Settings", true, "save", "delete", "restoreBackup", "writeBundle", "deleteBundle", "restoreBundleBackup");
            Mark(script, "Save", true, "write", "delete", "restoreBackup");
            Mark(script, "Storage", true, "set", "remove", "replace", "clear", "restoreBackup");
            Mark(script, "WorldArchive", false, "registerComponent", "restore", "load", "capture", "save", "delete", "restoreBackup");
            Mark(script, "Save", false, "migrate");
            Mark(script, "WorldState", false, "track", "untrack", "restore");
            Mark(script, "Input", false, "deleteProfile");
            Mark(script, "Physics", false, "createWorld");
            Mark(script, "Network.Variables", false, "resync", "create", "remove");
        }

        private static void Mark(Script script, string path, bool allowDuringShutdown, params string[] names)
        {
            var table = script.Globals;
            foreach (var part in path.Split('.'))
            {
                var value = table.Get(part);
                if (value.Type != DataType.Table) throw new InvalidOperationException("Missing policy module: " + path);
                table = value.Table;
            }
            var members = globals.GetOrCreateValue(table);
            foreach (var name in names)
            {
                if (table.Get(name).Type != DataType.ClrFunction) throw new InvalidOperationException("Missing native policy binding: " + path + "." + name);
                members[name] = new GlobalPermission(path + "." + name, allowDuringShutdown);
            }
        }

        private readonly struct GlobalPermission
        {
            internal readonly string Name;
            internal readonly bool AllowDuringShutdown;
            internal GlobalPermission(string name, bool allowDuringShutdown) { Name = name; AllowDuringShutdown = allowDuringShutdown; }
        }

        private sealed class Frame : IDisposable
        {
            internal readonly ResourceScope Scope;
            internal readonly Frame Previous;
            internal Frame(ResourceScope scope, Frame previous) { Scope = scope; Previous = previous; }
            public void Dispose()
            {
                if (current != this) throw new InvalidOperationException("Unbalanced execution policy frame.");
                current = Previous;
            }
        }
    }
}
