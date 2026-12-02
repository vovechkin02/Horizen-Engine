using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Presentation.PresentationResources;
using static Horizen.Entities.LuaValues;

namespace Horizen.Presentation.Audio
{
    /// <summary>Configures native per-voice filters without user code on the audio thread.</summary>
    internal static class AudioFilters
    {
        internal static void Configure(GameObject host, Table options)
        {
            Keys(options, "lowPass", "highPass", "echo", "distortion");
            var low = options.Get("lowPass");
            var high = options.Get("highPass");
            var echo = options.Get("echo");
            var distortion = options.Get("distortion");
            var lowCut = low.IsNil() ? 22000 : Range(low, 10, 22000);
            var highCut = high.IsNil() ? 10 : Range(high, 10, 22000);
            var echoOptions = echo.IsNil() ? null : Table(echo);
            if (echoOptions != null) Keys(echoOptions, "delay", "decay", "wet", "dry");
            var echoDelay = echoOptions == null ? 500 : Optional(echoOptions, "delay", 500, 10, 5000);
            var decay = echoOptions == null ? 0.5f : Optional(echoOptions, "decay", 0.5f, 0, 1);
            var wet = echoOptions == null ? 0.5f : Optional(echoOptions, "wet", 0.5f, 0, 1);
            var dry = echoOptions == null ? 1 : Optional(echoOptions, "dry", 1, 0, 1);
            var distortionLevel = distortion.IsNil() ? 0 : Range(distortion, 0, 1);
            var lowFilter = host.GetComponent<AudioLowPassFilter>();
            if (!low.IsNil())
            {
                if (lowFilter == null) lowFilter = host.AddComponent<AudioLowPassFilter>();
                lowFilter.cutoffFrequency = lowCut;
            }
            if (lowFilter != null) lowFilter.enabled = !low.IsNil();
            var highFilter = host.GetComponent<AudioHighPassFilter>();
            if (!high.IsNil())
            {
                if (highFilter == null) highFilter = host.AddComponent<AudioHighPassFilter>();
                highFilter.cutoffFrequency = highCut;
            }
            if (highFilter != null) highFilter.enabled = !high.IsNil();
            var echoFilter = host.GetComponent<AudioEchoFilter>();
            if (!echo.IsNil())
            {
                if (echoFilter == null) echoFilter = host.AddComponent<AudioEchoFilter>();
                echoFilter.delay = echoDelay; echoFilter.decayRatio = decay;
                echoFilter.wetMix = wet; echoFilter.dryMix = dry;
            }
            if (echoFilter != null) echoFilter.enabled = !echo.IsNil();
            var distortionFilter = host.GetComponent<AudioDistortionFilter>();
            if (!distortion.IsNil())
            {
                if (distortionFilter == null) distortionFilter = host.AddComponent<AudioDistortionFilter>();
                distortionFilter.distortionLevel = distortionLevel;
            }
            if (distortionFilter != null) distortionFilter.enabled = !distortion.IsNil();
        }
    }
}
