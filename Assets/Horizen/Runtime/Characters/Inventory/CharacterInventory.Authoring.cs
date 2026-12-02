using System;
using System.Linq;
using Horizen.Persistence;
using MoonSharp.Interpreter;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters.Inventory
{
    /// <summary>Detached item authoring; never mutates an initialized native action graph in place.</summary>
    internal sealed partial class CharacterInventory
    {
        private DynValue EditItemRecipe(DynValue input, Table changes)
        {
            Keys(changes, "name", "model", "animator", "thirdPersonModel", "thirdPersonAnimator", "attachments", "actions", "clearState", "instanceId", "slot", "animatorItemId");
            var original = ReadItemRecipe(input);
            var options = original.Get("options").Table;
            var clear = !changes.Get("clearState").IsNil() && Boolean(changes.Get("clearState"));
            // State identity and native action layout must not be silently changed by a construction edit.
            if (!original.Get("state").IsNil() && !clear && new[] { "instanceId", "slot", "actions" }.Any(key => !changes.Get(key).IsNil()))
                throw new ArgumentException("Structural identity or action changes require clearState=true.");
            foreach (var pair in changes.Pairs)
                if (pair.Key.String != "clearState") options.Set(pair.Key, pair.Value);
            var result = MakeItemRecipe(options);
            if (!clear && !original.Get("state").IsNil()) result.Table.Set("state", original.Get("state"));
            return DynValue.NewTable(ReadItemRecipe(result));
        }

        /// <summary>Composes a visual attachment with absolute native action overrides in a new portable recipe.</summary>
        private DynValue ApplyAttachmentRecipe(DynValue input, Table spec)
        {
            Keys(spec, "visual", "overrides", "clearState");
            var recipe = ReadItemRecipe(input);
            var options = recipe.Get("options").Table;
            var visual = Table(spec.Get("visual"));
            var attachments = options.Get("attachments").IsNil() ? new Table(script) : Table(options.Get("attachments"));
            if (attachments.Length >= 16) throw new ArgumentException("Attachment capacity exceeded.");
            attachments.Set(attachments.Length + 1, LuaDataCodec.Copy(script, DynValue.NewTable(visual)));
            ParseAttachments(DynValue.NewTable(attachments));
            options.Set("attachments", DynValue.NewTable(attachments));
            if (!spec.Get("overrides").IsNil())
            {
                var overrides = Table(spec.Get("overrides"));
                if (overrides.MetaTable != null || overrides.Length > 8 || overrides.Pairs.Count() != overrides.Length) throw new ArgumentException("Expected up to eight attachment action overrides.");
                var actions = Table(options.Get("actions"));
                var seen = new System.Collections.Generic.HashSet<int>();
                for (var i = 1; i <= overrides.Length; i++)
                {
                    var row = Table(overrides.Get(i)); Keys(row, "action", "properties");
                    var index = Integer(row.Get("action"), 0, actions.Length - 1);
                    if (!seen.Add(index)) throw new ArgumentException("Duplicate attachment action override.");
                    var target = Table(actions.Get(index + 1)); var properties = Table(row.Get("properties"));
                    Keys(properties, "damage", "range", "spread", "useRate", "speed", "absorption", "requireAim", "absorbExplosions", "radius", "offset", "velocity");
                    var kind = String(target.Get("type")).ToLowerInvariant();
                    var permitted = kind switch
                    {
                        "shootable" => new[] { "damage", "range", "spread", "useRate", "speed" },
                        "melee" => new[] { "damage", "useRate", "radius", "offset" },
                        "magic" => new[] { "damage", "range", "useRate", "radius" },
                        "throwable" => new[] { "damage", "useRate", "velocity" },
                        "shield" => new[] { "absorption", "requireAim", "absorbExplosions" },
                        "usable" => new[] { "useRate" },
                        _ => Array.Empty<string>()
                    };
                    if (!target.Get("modules").IsNil() && Table(target.Get("modules")).Length != 0 && properties.Pairs.Any()) throw new ArgumentException("Remove explicit native module patches through recipe editing before applying gameplay overrides.");
                    foreach (var pair in properties.Pairs)
                    {
                        var key = pair.Key.String;
                        if (!permitted.Contains(key) || kind == "shootable" && (key == "range" && !target.Get("projectile").IsNil() || key == "speed" && target.Get("projectile").IsNil()) || kind == "melee" && (key == "radius" || key == "offset") && !target.Get("hitboxes").IsNil())
                            throw new ArgumentException("Attachment override does not apply to the selected native action: " + key);
                        target.Set(pair.Key, pair.Value);
                    }
                }
            }
            var clear = !spec.Get("clearState").IsNil() && Boolean(spec.Get("clearState"));
            var result = MakeItemRecipe(options);
            if (!clear && !recipe.Get("state").IsNil()) result.Table.Set("state", recipe.Get("state"));
            // Overrides are compiled into absolute construction fields, not applied repeatedly on restoration.
            return DynValue.NewTable(ReadItemRecipe(result));
        }
    }
}
