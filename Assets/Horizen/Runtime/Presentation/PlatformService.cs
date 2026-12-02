using System;
using Horizen.Networking;
using MoonSharp.Interpreter;
using UnityEngine;
using UnityEngine.Rendering;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Presentation
{
    /// <summary>Local player display, cursor, platform and frame pacing controls.</summary>
    internal sealed class PlatformService : IDisposable
    {
        private readonly PresentationResources resources;
        private (int Width, int Height, FullScreenMode Mode)? screen;
        private (bool Visible, CursorLockMode Mode)? cursor;
        private int? frameRate;
        private float? timeScale;
        private bool? hdrBaseline;
        private bool? tonemapBaseline;
        private Script Script => resources.Script;
        internal PlatformService(PresentationResources resources) { this.resources = resources; }
        private static bool HasDisplay => Application.isPlaying && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;
        private static void RequireDisplay() { if (!HasDisplay) throw new ScriptRuntimeException("A graphical player is required."); }
        internal void Register()
        {
            var display = resources.Module("Screen");
            Bind(display, "getSize", 0, 0, a => Resolution(Screen.width, Screen.height, Screen.currentResolution.refreshRateRatio.value));
            Bind(display, "getSafeArea", 0, 0, a =>
            {
                var rect = Screen.safeArea; var table = new Table(Script);
                table.Set("x", DynValue.NewNumber(rect.x)); table.Set("y", DynValue.NewNumber(rect.y)); table.Set("width", DynValue.NewNumber(rect.width)); table.Set("height", DynValue.NewNumber(rect.height)); return DynValue.NewTable(table);
            });
            Bind(display, "getMode", 0, 0, a => DynValue.NewString(Screen.fullScreenMode.ToString()));
            Bind(display, "getHdr", 0, 0, a =>
            {
                var settings = HasDisplay ? HDROutputSettings.main : null;
                var table = new Table(Script);
                table.Set("available", DynValue.NewBoolean(HasDisplay && settings != null && settings.available));
                table.Set("active", DynValue.NewBoolean(HasDisplay && settings != null && settings.active));
                table.Set("pending", DynValue.NewBoolean(HasDisplay && settings != null && settings.HDRModeChangeRequested));
                return DynValue.NewTable(table);
            });
            Bind(display, "requestHdr", 1, 1, a =>
            {
                RequireDisplay(); var value = Boolean(a[0]); var settings = HDROutputSettings.main;
                if (settings == null || !settings.available || settings.HDRModeChangeRequested) throw new ScriptRuntimeException("HDR output unavailable or transition pending.");
                hdrBaseline ??= settings.active;
                settings.RequestHDRModeChange(value); return DynValue.Nil;
            });
            Bind(display, "setHdrTonemapping", 1, 1, a =>
            {
                RequireDisplay(); var value = Boolean(a[0]); var settings = HDROutputSettings.main;
                if (settings == null || !settings.active) throw new ScriptRuntimeException("HDR output is not active.");
                tonemapBaseline ??= settings.automaticHDRTonemapping;
                settings.automaticHDRTonemapping = value; return DynValue.Nil;
            });
            Bind(display, "getDpi", 0, 0, a => DynValue.NewNumber(Screen.dpi));
            Bind(display, "getResolutions", 0, 0, a =>
            {
                var table = new Table(Script); var index = 0;
                foreach (var mode in Screen.resolutions)
                { if (index >= 256) break; table.Set(++index, Resolution(mode.width, mode.height, mode.refreshRateRatio.value)); }
                return DynValue.NewTable(table);
            });
            Bind(display, "setResolution", 2, 3, a =>
            {
                RequireDisplay(); var width = Int(a[0], 320, 16384); var height = Int(a[1], 200, 16384);
                var mode = a.Count == 3 ? EnumValue<FullScreenMode>(a[2]) : Screen.fullScreenMode;
                screen ??= (Screen.width, Screen.height, Screen.fullScreenMode);
                Screen.SetResolution(width, height, mode); return DynValue.Nil;
            });
            var pointer = resources.Module("Cursor");
            Bind(pointer, "getVisible", 0, 0, a => DynValue.NewBoolean(Cursor.visible));
            Bind(pointer, "getLockMode", 0, 0, a => DynValue.NewString(Cursor.lockState.ToString()));
            Bind(pointer, "set", 2, 2, a =>
            {
                RequireDisplay(); var visible = Boolean(a[0]); var mode = EnumValue<CursorLockMode>(a[1]);
                cursor ??= (Cursor.visible, Cursor.lockState); Cursor.lockState = mode; Cursor.visible = visible; return DynValue.Nil;
            });
            var application = Script.Globals.Get("Application").Table;
            Bind(application, "getInfo", 0, 0, a =>
            {
                var table = new Table(Script);
                table.Set("platform", DynValue.NewString(Application.platform.ToString())); table.Set("unityVersion", DynValue.NewString(Application.unityVersion));
                table.Set("version", DynValue.NewString(Application.version)); table.Set("language", DynValue.NewString(Application.systemLanguage.ToString()));
                table.Set("editor", DynValue.NewBoolean(Application.isEditor)); table.Set("batchMode", DynValue.NewBoolean(Application.isBatchMode));
                table.Set("focused", DynValue.NewBoolean(Application.isFocused)); table.Set("headless", DynValue.NewBoolean(SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null));
                table.Set("processorCount", DynValue.NewNumber(SystemInfo.processorCount)); table.Set("systemMemoryMB", DynValue.NewNumber(SystemInfo.systemMemorySize)); return DynValue.NewTable(table);
            });
            Bind(application, "getTargetFrameRate", 0, 0, a => DynValue.NewNumber(Application.targetFrameRate));
            Bind(application, "setTargetFrameRate", 1, 1, a =>
            {
                var value = Int(a[0], -1, 1000); if (value < 1 && value != -1) throw new ScriptRuntimeException("Frame rate must be -1 or positive.");
                frameRate ??= Application.targetFrameRate; Application.targetFrameRate = value; return DynValue.Nil;
            });
            var time = Script.Globals.Get("Time").Table;
            Bind(time, "getScale", 0, 0, a => DynValue.NewNumber(Time.timeScale));
            Bind(time, "setScale", 1, 1, a =>
            {
                if (NetworkAuthority.SessionActive) throw new ScriptRuntimeException("Time scale cannot be changed during multiplayer.");
                SetTimeScale(Range(a[0], 0, 4)); return DynValue.Nil;
            });
            Bind(time, "getDeltaTime", 0, 0, a => DynValue.NewNumber(Time.deltaTime));
            Bind(time, "getUnscaledDeltaTime", 0, 0, a => DynValue.NewNumber(Time.unscaledDeltaTime));
            Bind(time, "getFrameCount", 0, 0, a => DynValue.NewNumber(Time.frameCount));
        }
        internal void SetTimeScale(float value)
        {
            if (NetworkAuthority.SessionActive || float.IsNaN(value) || value < 0 || value > 4) throw new ScriptRuntimeException("Invalid offline time scale.");
            timeScale ??= Time.timeScale;
            Time.timeScale = value;
        }
        private DynValue Resolution(int width, int height, double refresh)
        {
            var table = new Table(Script); table.Set("width", DynValue.NewNumber(width)); table.Set("height", DynValue.NewNumber(height));
            table.Set("refreshRate", DynValue.NewNumber(double.IsNaN(refresh) || double.IsInfinity(refresh) ? 0 : refresh)); return DynValue.NewTable(table);
        }
        private static T EnumValue<T>(DynValue value) where T : struct, Enum
        {
            if (!Enum.TryParse<T>(String(value), true, out var parsed) || !Enum.IsDefined(typeof(T), parsed)) throw new ScriptRuntimeException("Unsupported platform option.");
            return parsed;
        }
        internal void Poll()
        {
            if (timeScale.HasValue && NetworkAuthority.SessionActive) { Time.timeScale = timeScale.Value; timeScale = null; }
        }
        public void Dispose()
        {
            if (HasDisplay && HDROutputSettings.main != null)
            {
                var settings = HDROutputSettings.main;
                if (tonemapBaseline.HasValue && settings.active) settings.automaticHDRTonemapping = tonemapBaseline.Value;
                if (hdrBaseline.HasValue && settings.available && !settings.HDRModeChangeRequested && settings.active != hdrBaseline.Value) settings.RequestHDRModeChange(hdrBaseline.Value);
            }
            if (timeScale.HasValue) Time.timeScale = timeScale.Value;
            if (frameRate.HasValue) Application.targetFrameRate = frameRate.Value;
            if (HasDisplay && cursor.HasValue) { Cursor.lockState = cursor.Value.Mode; Cursor.visible = cursor.Value.Visible; }
            if (HasDisplay && screen.HasValue) Screen.SetResolution(screen.Value.Width, screen.Value.Height, screen.Value.Mode);
        }
    }
}
