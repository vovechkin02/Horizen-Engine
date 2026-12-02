using System;
using System.Collections.Generic;
using MoonSharp.Interpreter;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Persistence
{
    /// <summary>Runs explicit sequential data migrations without modifying the stored record or its backup.</summary>
    internal sealed class SaveMigrationService
    {
        private readonly Script script;
        private readonly Func<DynValue, DynValue[], DynValue> invoke;
        private bool migrating;

        internal SaveMigrationService(Script script, Func<DynValue, DynValue[], DynValue> invoke)
        {
            this.script = script;
            this.invoke = invoke;
        }

        internal void Register()
        {
            var module = script.Globals.Get("Save").Table;
            Bind(module, "migrate", 3, 3, a => Migrate(a[0], Int(a[1], 1, int.MaxValue), Table(a[2])));
        }

        private DynValue Migrate(DynValue input, int target, Table steps)
        {
            if (migrating || steps.MetaTable != null) throw new InvalidOperationException("Invalid or recursive save migration.");
            var record = Table(LuaDataCodec.Copy(script, input));
            var original = Int(record.Get("schema"), 1, int.MaxValue);
            if (record.Get("data").IsNil() || target < original || (long)target - original > 32) throw new ArgumentException("Expected a forward migration of at most 32 versions.");
            var callbacks = new List<DynValue>();
            for (var version = original; version < target; version++)
            {
                var callback = steps.Get(version);
                if (callback.Type != DataType.Function) throw new ArgumentException("Missing migration from schema " + version);
                callbacks.Add(callback);
            }
            migrating = true;
            try
            {
                var data = record.Get("data");
                for (var i = 0; i < callbacks.Count; i++)
                {
                    var version = original + i;
                    var next = invoke(callbacks[i], new[] { data, DynValue.NewNumber(version), DynValue.NewNumber(version + 1) });
                    if (next.IsNil()) throw new InvalidOperationException("Migration returned nil.");
                    data = LuaDataCodec.Copy(script, next);
                }
                record.Set("schema", DynValue.NewNumber(target)); record.Set("data", data);
                return LuaDataCodec.Copy(script, DynValue.NewTable(record));
            }
            finally { migrating = false; }
        }
    }
}
