using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Horizen.Assets;
using Horizen.Events;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Localization
{
    /// <summary>VM-local translation catalogs, fallback resolution and bounded formatting.</summary>
    internal sealed class LocalizationService
    {
        private const int MaxEntries = 4096;
        private const int MaxCatalogCharacters = 1024 * 1024;
        private static readonly string[] Forms = { "zero", "one", "two", "few", "many", "other" };
        private static readonly Regex Placeholder = new Regex(@"\{([A-Za-z_][A-Za-z0-9_]{0,63})\}");
        private readonly Script script;
        private readonly AssetService assets;
        private readonly LuaScheduler scheduler;
        private readonly LuaEventBus events;
        private readonly Func<CallbackArguments, int, ResourceScope> scope;
        private readonly Dictionary<string, Dictionary<string, Translation>> catalogs = new Dictionary<string, Dictionary<string, Translation>>(StringComparer.OrdinalIgnoreCase);
        private string locale = "en";
        private string fallback = "en";

        internal LocalizationService(Script script, AssetService assets, LuaScheduler scheduler, LuaEventBus events, Func<CallbackArguments, int, ResourceScope> scope)
        {
            this.script = script; this.assets = assets; this.scheduler = scheduler; this.events = events; this.scope = scope;
        }

        internal void Register()
        {
            var table = new Table(script); script.Globals.Set("Localization", DynValue.NewTable(table));
            Bind(table, "register", 2, 2, a => { Replace(Locale(a[0]), ParseTable(Table(a[1]))); return DynValue.True; });
            Bind(table, "load", 2, 3, a =>
            {
                var language = Locale(a[0]); var address = String(a[1]);
                return scheduler.Token(assets.Source(address, scope(a, 2), source => Replace(language, ParseJson(source))));
            });
            Bind(table, "remove", 1, 1, a => { var language = Locale(a[0]); var removed = catalogs.Remove(language); if (removed) Changed(); return DynValue.NewBoolean(removed); });
            Bind(table, "setLocale", 1, 1, a => { var value = Locale(a[0]); if (value != locale) { locale = value; Changed(); } return DynValue.NewString(locale); });
            Bind(table, "getLocale", 0, 0, a => DynValue.NewString(locale));
            Bind(table, "setFallback", 1, 1, a => { var value = Locale(a[0]); if (value != fallback) { fallback = value; Changed(); } return DynValue.NewString(fallback); });
            Bind(table, "getDirection", 0, 0, a => DynValue.NewString(Culture(locale).TextInfo.IsRightToLeft ? "rtl" : "ltr"));
            Bind(table, "getFallback", 0, 0, a => DynValue.NewString(fallback));
            Bind(table, "getSystemLocale", 0, 0, a => DynValue.NewString(CultureInfo.CurrentUICulture.Name));
            Bind(table, "getLocales", 0, 0, a => List(catalogs.Keys.OrderBy(x => x, StringComparer.Ordinal)));
            Bind(table, "getKeys", 0, 1, a =>
            {
                var language = a.Count == 1 ? Locale(a[0]) : locale;
                return List(catalogs.TryGetValue(language, out var catalog) ? catalog.Keys.OrderBy(x => x, StringComparer.Ordinal) : Enumerable.Empty<string>());
            });
            Bind(table, "has", 1, 1, a => DynValue.NewBoolean(Find(Key(a[0]), out _) != null));
            Bind(table, "get", 1, 2, a => Render(Key(a[0]), null, a.Count == 2 ? Table(a[1]) : null));
            Bind(table, "plural", 2, 3, a => Render(Key(a[0]), Count(a[1]), a.Count == 3 ? Table(a[2]) : null));
            Bind(table, "ordinal", 2, 3, a => Render(Key(a[0]), Count(a[1]), a.Count == 3 ? Table(a[2]) : null, true));
            Bind(table, "pluralCategory", 1, 3, a =>
            {
                var language = a.Count > 1 && !a[1].IsNil() ? Locale(a[1]) : locale;
                var ordinal = a.Count > 2 && Boolean(a[2]);
                return DynValue.NewString(a[0].Type == DataType.String
                    ? PluralRules.Category(language, a[0].String, ordinal)
                    : PluralRules.Category(language, Count(a[0]), ordinal));
            });
            script.DoString(@"local localization = Localization
                function localization.bindText(element, key, arguments, owner)
                    local parameters = arguments and Data.copy(arguments) or nil
                    local function update()
                        if parameters == nil then element:setText(localization.get(key))
                        else element:setText(localization.get(key, parameters)) end
                    end
                    update()
                    local token
                    token = Events.on('localization.changed', function()
                        if not element:isAlive() then Events.off(token); return end
                        update()
                    end, owner)
                    return token
                end
                function localization.bindDirection(element, horizontal, owner)
                    local function update()
                        local rtl = localization.getDirection() == 'rtl'
                        element:removeClass(rtl and 'horizen-ltr' or 'horizen-rtl')
                        element:addClass(rtl and 'horizen-rtl' or 'horizen-ltr')
                        if horizontal then element:setStyle({direction=rtl and 'RowReverse' or 'Row'}) end
                    end
                    update()
                    local token
                    token = Events.on('localization.changed', function()
                        if not element:isAlive() then Events.off(token); return end
                        update()
                    end, owner)
                    return token
                end", null, "Horizen/localized-ui");
            Horizen.Development.ApiContracts.Record(table, "bindText", 2, 4, false);
            Horizen.Development.ApiContracts.Record(table, "bindDirection", 1, 3, false);
            Bind(table, "formatNumber", 1, 2, a =>
            {
                var digits = a.Count == 2 ? Int(a[1], 0, 8) : 2;
                return DynValue.NewString(Count(a[0]).ToString("N" + digits, Culture(locale)));
            });
            Bind(table, "formatDate", 1, 2, a =>
            {
                var seconds = Count(a[0]);
                if (Math.Truncate(seconds) != seconds || seconds < -62135596800d || seconds > 253402300799d) throw new ScriptRuntimeException("Expected a valid Unix timestamp in seconds.");
                var style = a.Count == 2 ? String(a[1]) : "date";
                var format = style switch { "date" => "d", "time" => "t", "dateTime" => "g", _ => throw new ScriptRuntimeException("Unknown date format.") };
                return DynValue.NewString(DateTimeOffset.FromUnixTimeSeconds((long)seconds).UtcDateTime.ToString(format, Culture(locale)));
            });
        }

        private static string Locale(DynValue value)
        {
            var text = String(value).Replace('_', '-');
            if (text.Length > 35 || !Regex.IsMatch(text, @"\A[A-Za-z]{2,3}(?:-[A-Za-z0-9]{2,8}){0,4}\z")) throw new ScriptRuntimeException("Invalid locale tag.");
            return text.ToLowerInvariant();
        }
        private static string Key(DynValue value)
        {
            var key = String(value);
            if (key.Length > 128 || !Regex.IsMatch(key, @"\A[A-Za-z0-9_.-]+\z")) throw new ScriptRuntimeException("Invalid translation key.");
            return key;
        }
        private static double Count(DynValue value)
        {
            if (value.Type != DataType.Number || double.IsNaN(value.Number) || double.IsInfinity(value.Number) || Math.Abs(value.Number) > 9007199254740991d) throw new ScriptRuntimeException("Expected finite number.");
            return value.Number;
        }
        private static CultureInfo Culture(string language)
        {
            try { return CultureInfo.GetCultureInfo(language); }
            catch (CultureNotFoundException) { return CultureInfo.InvariantCulture; }
        }
        private Dictionary<string, Translation> ParseTable(Table source)
        {
            if (source.MetaTable != null) throw new ScriptRuntimeException("Expected plain translation catalog.");
            var result = new Dictionary<string, Translation>(StringComparer.Ordinal);
            var total = 0;
            foreach (var pair in source.Pairs)
            {
                var translation = new Translation();
                if (pair.Value.Type == DataType.String) translation.Values.Add("other", Text(pair.Value, 4096));
                else
                {
                    var forms = Table(pair.Value); Keys(forms, Forms);
                    foreach (var form in forms.Pairs) translation.Values.Add(form.Key.String, Text(form.Value, 4096));
                }
                Add(result, Key(pair.Key), translation, ref total);
            }
            return result;
        }
        internal static void ValidateAsset(string source) => ParseJson(source);
        private static Dictionary<string, Translation> ParseJson(string source)
        {
            if (source == null || source.Length > MaxCatalogCharacters) throw new ArgumentException("Translation asset too large.");
            var file = JsonUtility.FromJson<CatalogFile>(source);
            if (file == null || file.schema != 1 || file.entries == null || file.entries.Length > MaxEntries) throw new ArgumentException("Invalid translation catalog schema.");
            var result = new Dictionary<string, Translation>(StringComparer.Ordinal); var total = 0;
            foreach (var entry in file.entries)
            {
                if (entry == null || entry.key == null) throw new ArgumentException("Invalid translation entry.");
                var translation = new Translation();
                if (entry.kind == "text")
                {
                    if (entry.text == null || (entry.forms != null && entry.forms.Length != 0)) throw new ArgumentException("Invalid text translation.");
                    translation.Values.Add("other", entry.text);
                }
                else if (entry.kind == "plural")
                {
                    if (!string.IsNullOrEmpty(entry.text) || entry.forms == null || entry.forms.Length < 1 || entry.forms.Length > Forms.Length) throw new ArgumentException("Invalid plural translation.");
                    foreach (var form in entry.forms)
                    {
                        if (form == null || !Forms.Contains(form.category, StringComparer.Ordinal) || form.text == null) throw new ArgumentException("Invalid plural form.");
                        translation.Values.Add(form.category, form.text);
                    }
                }
                else throw new ArgumentException("Translation kind must be text or plural.");
                Add(result, Key(DynValue.NewString(entry.key)), translation, ref total);
            }
            return result;
        }
        private static void Add(Dictionary<string, Translation> result, string key, Translation translation, ref int total)
        {
            if (result.Count >= MaxEntries || !translation.Values.ContainsKey("other")) throw new ArgumentException("Catalog capacity exceeded or missing other form.");
            foreach (var value in translation.Values.Values)
            {
                total += value.Length;
                if (value.Length > 4096 || total > MaxCatalogCharacters) throw new ArgumentException("Translation exceeds catalog limits.");
            }
            result.Add(key, translation);
        }
        private void Replace(string language, Dictionary<string, Translation> values)
        {
            if (catalogs.Count >= 32 && !catalogs.ContainsKey(language)) throw new ScriptRuntimeException("Too many locale catalogs.");
            catalogs[language] = values; Changed();
        }
        private void Changed()
        {
            var table = new Table(script); table.Set("locale", DynValue.NewString(locale)); table.Set("fallback", DynValue.NewString(fallback));
            events.Emit("global:localization.changed", DynValue.NewTable(table));
        }
        private IEnumerable<string> Chain()
        {
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in new[] { locale, fallback })
            {
                var candidate = root;
                while (candidate.Length != 0)
                {
                    if (visited.Add(candidate)) yield return candidate;
                    var separator = candidate.LastIndexOf('-');
                    candidate = separator < 0 ? "" : candidate.Substring(0, separator);
                }
            }
        }
        private Translation Find(string key, out string language)
        {
            foreach (var candidate in Chain())
                if (catalogs.TryGetValue(candidate, out var catalog) && catalog.TryGetValue(key, out var value)) { language = candidate; return value; }
            language = locale; return null;
        }
        private DynValue Render(string key, double? count, Table args, bool ordinal = false)
        {
            var translation = Find(key, out var language);
            if (translation == null) return DynValue.NewString(key);
            if (args != null && args.MetaTable != null) throw new ScriptRuntimeException("Expected plain formatting arguments.");
            var category = count.HasValue ? PluralRules.Category(language, count.Value, ordinal) : "other";
            var source = translation.Values.TryGetValue(category, out var text) ? text : translation.Values["other"];
            var culture = Culture(locale);
            var formatted = Placeholder.Replace(source, match =>
            {
                var name = match.Groups[1].Value;
                if (count.HasValue && name == "count") return count.Value.ToString(culture);
                var value = args?.Get(name) ?? DynValue.Nil;
                if (value.IsNil()) return match.Value;
                if (value.Type == DataType.String) return Text(value, 4096);
                if (value.Type == DataType.Number) return Count(value).ToString(culture);
                if (value.Type == DataType.Boolean) return value.Boolean ? "true" : "false";
                throw new ScriptRuntimeException("Formatting arguments must be scalar values.");
            });
            if (formatted.Length > 16384) throw new ScriptRuntimeException("Formatted translation too large.");
            return DynValue.NewString(formatted);
        }
        private DynValue List(IEnumerable<string> items)
        {
            var table = new Table(script); var index = 0;
            foreach (var item in items) table.Set(++index, DynValue.NewString(item));
            return DynValue.NewTable(table);
        }
        private sealed class Translation { internal readonly Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.Ordinal); }
        [Serializable] private sealed class CatalogFile { public int schema; public Entry[] entries; }
        [Serializable] private sealed class Entry { public string key, kind, text; public Form[] forms; }
        [Serializable] private sealed class Form { public string category, text; }
    }
}
