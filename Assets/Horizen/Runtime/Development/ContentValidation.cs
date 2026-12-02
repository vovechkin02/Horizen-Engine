using System;
using Horizen.Localization;
using MoonSharp.Interpreter;

namespace Horizen.Development
{
    /// <summary>Compile-only checks for tooling; these functions are not exposed to Lua.</summary>
    public static class ContentValidation
    {
        public static void ValidateLua(string source, string name)
        {
            if (source == null || source.Length > 4 * 1024 * 1024) throw new ArgumentException("Script exceeds validation size limit.");
            var parser = new Script(CoreModules.Preset_HardSandbox | CoreModules.Metatables | CoreModules.ErrorHandling | CoreModules.Coroutine);
            parser.LoadString(source, null, name);
        }
        public static void ValidateLocalization(string json) => LocalizationService.ValidateAsset(json);
    }
}
