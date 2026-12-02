using System;
using Horizen.Configuration;
using Horizen.Core;
using Horizen.Entities;
using MoonSharp.Interpreter;

namespace Horizen.Scripting
{
    /// <summary>Registers explicitly allowed APIs; no automatic CLR exposure is used.</summary>
    public sealed class LuaBindingRegistry
    {
        private readonly GameManifest manifest;
        private readonly IGameLog log;
        private readonly Action<int> requestQuit;

        public LuaBindingRegistry(GameManifest manifest, IGameLog log, Action<int> requestQuit)
        {
            this.manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.requestQuit = requestQuit ?? throw new ArgumentNullException(nameof(requestQuit));
        }

        /// <summary>Installs the core public Lua globals.</summary>
        public void Register(Script script)
        {
            var engine = new Table(script);
            engine.Set("version", DynValue.NewString(GameManifest.EngineVersion));
            engine.Set("gameId", DynValue.NewString(manifest.id));
            script.Globals.Set("Engine", DynValue.NewTable(engine));

            var logging = new Table(script);
            RegisterLog(logging, "info", log.Info);
            RegisterLog(logging, "warning", log.Warning);
            RegisterLog(logging, "error", log.Error);
            script.Globals.Set("Log", DynValue.NewTable(logging));

            var application = new Table(script);
            LuaValues.Bind(application, "quit", 0, 1, arguments =>
            {
                var exitCode = 0;
                if (arguments.Count > 1)
                {
                    throw new ScriptRuntimeException("Application.quit expects zero or one argument.");
                }

                if (arguments.Count == 1)
                {
                    var value = arguments[0];
                    if (value.Type != DataType.Number || double.IsNaN(value.Number) ||
                        double.IsInfinity(value.Number) || value.Number < 0 || value.Number > 255 ||
                        Math.Truncate(value.Number) != value.Number)
                    {
                        throw new ScriptRuntimeException("Exit code must be an integer from 0 to 255.");
                    }

                    exitCode = (int)value.Number;
                }

                requestQuit(exitCode);
                return DynValue.Nil;
            });
            script.Globals.Set("Application", DynValue.NewTable(application));
            var deployment = new Table(script);
            script.Globals.Set("Deployment", DynValue.NewTable(deployment));
            LuaValues.Bind(deployment, "getLaunchOptions", 0, 0, arguments =>
            {
                var options = DeploymentLaunchOptions.Parse(Environment.GetCommandLineArgs());
                var value = new Table(script);
                value.Set("role", DynValue.NewString(options.Role));
                value.Set("port", DynValue.NewNumber(options.Port));
                value.Set("address", DynValue.NewString(options.Address));
                value.Set("listenAddress", DynValue.NewString(options.ListenAddress));
                return DynValue.NewTable(value);
            });
        }

        private static void RegisterLog(Table table, string name, Action<string> write)
        {
            LuaValues.Bind(table, name, 1, 1, arguments =>
            {
                if (arguments.Count != 1 || arguments[0].Type != DataType.String)
                {
                    throw new ScriptRuntimeException($"Log.{name} expects one string.");
                }

                write(arguments[0].String);
                return DynValue.Nil;
            });
        }
    }
}
