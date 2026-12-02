using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Entities;
using Horizen.Lifetimes;
using MoonSharp.Interpreter;
using UnityEngine;
using UnityEngine.Audio;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Presentation.Audio
{
    /// <summary>Scope-owned audio voices and exposed mixer parameters; no remote audio simulation.</summary>
    internal sealed class AudioService : IDisposable
    {
        private readonly PresentationResources resources;
        private readonly EntityService entities;
        private readonly List<Voice> voices = new List<Voice>();
        private readonly Dictionary<AudioMixer, Mixer> mixers = new Dictionary<AudioMixer, Mixer>();
        private readonly Dictionary<string, Bus> buses = new Dictionary<string, Bus>(StringComparer.Ordinal);
        private float? originalVolume;
        private bool? originalPause;
        private Script Script => resources.Script;
        internal AudioService(PresentationResources resources, EntityService entities) { this.resources = resources; this.entities = entities; }

        internal void Register()
        {
            var audio = resources.Module("Audio");
            Bind(audio, "play", 1, 3, args => Play(String(args[0]), args.Count > 1 && !args[1].IsNil() ? Table(args[1]) : new Table(Script), resources.Scope(args, 2)));
            Bind(audio, "createBus", 1, 3, args => CreateBus(String(args[0]), args.Count > 1 && !args[1].IsNil() ? Table(args[1]) : new Table(Script), resources.Scope(args, 2)));
            Bind(audio, "getBus", 1, 1, args => buses.TryGetValue(String(args[0]), out var bus) && bus.Alive ? bus.Handle : DynValue.Nil);
            Bind(audio, "getDspTime", 0, 0, args => DynValue.NewNumber(AudioSettings.dspTime));
            Bind(audio, "getOutputSampleRate", 0, 0, args => DynValue.NewNumber(AudioSettings.outputSampleRate));
            Bind(audio, "getVoices", 0, 0, args =>
            {
                var table = new Table(Script); var i = 0;
                foreach (var voice in voices.Where(v => v.Alive)) table.Set(++i, voice.Handle);
                return DynValue.NewTable(table);
            });
            Bind(audio, "stopAll", 0, 0, args => { foreach (var voice in voices.ToArray()) voice.Scope.Dispose(); return DynValue.Nil; });
            Bind(audio, "getMasterVolume", 0, 0, args => DynValue.NewNumber(AudioListener.volume));
            Bind(audio, "setMasterVolume", 1, 1, args => { var value = Range(args[0], 0, 1); originalVolume ??= AudioListener.volume; AudioListener.volume = value; return DynValue.Nil; });
            Bind(audio, "isPaused", 0, 0, args => DynValue.NewBoolean(AudioListener.pause));
            Bind(audio, "setPaused", 1, 1, args => { var value = Boolean(args[0]); originalPause ??= AudioListener.pause; AudioListener.pause = value; return DynValue.Nil; });
            Bind(audio, "openMixer", 1, 2, args => resources.Load(resources.Scope(args, 1), "audio-mixer", new[] { (String(args[0]), "audioMixer") }, (scope, loaded) =>
            {
                var mixer = loaded[0] as AudioMixer ?? throw new InvalidOperationException("Missing AudioMixer asset.");
                if (mixers.ContainsKey(mixer) || mixers.Count >= 16) throw new InvalidOperationException("Mixer is already controlled or capacity exceeded.");
                var handle = new Mixer(this, scope, mixer); scope.Track(handle); mixers.Add(mixer, handle); return handle.Handle;
            }));
        }

        private DynValue Play(string address, Table options, ResourceScope owner)
        {
            if (!Application.isPlaying) throw new ScriptRuntimeException("Audio playback requires Play Mode.");
            Keys(options, "volume", "pitch", "loop", "spatialBlend", "position", "follow", "minDistance", "maxDistance", "mixerGroup", "priority", "startPaused", "ignoreListenerPause", "delay", "pan", "doppler", "spread", "bus");
            Bus bus = null;
            if (!options.Get("bus").IsNil())
            {
                var name = String(options.Get("bus"));
                if (!buses.TryGetValue(name, out bus) || !bus.Alive) throw new ScriptRuntimeException("Unknown audio bus.");
                ExecutionPolicy.RequireOwnership(bus.Scope);
            }
            var volume = Optional(options, "volume", 1, 0, 1); var pitch = Optional(options, "pitch", 1, 0.01f, 3);
            var spatial = Optional(options, "spatialBlend", 0, 0, 1); var loop = OptionalBool(options, "loop", false);
            var min = Optional(options, "minDistance", 1, 0.01f, 100000); var max = Optional(options, "maxDistance", 500, min, 100000);
            var paused = OptionalBool(options, "startPaused", false); var ignorePause = OptionalBool(options, "ignoreListenerPause", false);
            var delay = Optional(options, "delay", 0, 0, 300);
            if (delay > 0 && paused) throw new ScriptRuntimeException("Scheduled playback cannot start paused.");
            var pan = Optional(options, "pan", 0, -1, 1);
            var doppler = Optional(options, "doppler", 1, 0, 5);
            var spread = Optional(options, "spread", 0, 0, 360);
            var priority = options.Get("priority").IsNil() ? 128 : Int(options.Get("priority"), 0, 256);
            var follow = options.Get("follow").IsNil() ? null : entities.Resolve(options.Get("follow"));
            if (follow != null && !options.Get("position").IsNil()) throw new ScriptRuntimeException("Choose either position or follow.");
            var position = options.Get("position").IsNil() ? Vector3.zero : Vector(options.Get("position"));
            var requests = new List<(string, string)> { (address, "audio") };
            if (!options.Get("mixerGroup").IsNil()) requests.Add((String(options.Get("mixerGroup")), "audioMixerGroup"));
            return resources.Load(owner, "audio-voice", requests, (scope, loaded) =>
            {
                if (voices.Count >= 128 || follow != null && !follow.Alive || bus != null && !bus.Alive) throw new InvalidOperationException("Audio voice limit or invalid follow entity.");
                var clip = loaded[0] as AudioClip ?? throw new InvalidOperationException("Missing AudioClip.");
                var host = new GameObject("Horizen Audio Voice");
                host.SetActive(false); UnityEngine.Object.DontDestroyOnLoad(host);
                scope.Track(new Cleanup(() => { if (host != null) host.SetActive(false); Destroy(host); }));
                host.transform.position = follow != null ? follow.Object.transform.position : position;
                var source = host.AddComponent<AudioSource>(); source.playOnAwake = false; source.clip = clip;
                source.volume = volume; source.pitch = pitch; source.loop = loop; source.spatialBlend = spatial;
                source.panStereo = pan; source.dopplerLevel = doppler; source.spread = spread;
                source.minDistance = min; source.maxDistance = max; source.priority = priority; source.ignoreListenerPause = ignorePause;
                if (loaded.Length > 1) source.outputAudioMixerGroup = loaded[1] as AudioMixerGroup ?? throw new InvalidOperationException("Missing mixer group.");
                host.SetActive(true);
                var voice = new Voice(this, scope, source, follow, paused, bus, volume); scope.Track(voice); voices.Add(voice);
                if (bus != null) scope.Track(bus.Scope.TrackDependency(new Cleanup(scope.Dispose)));
                if (follow != null) voice.FollowRegistration = follow.Scope.Track(new Cleanup(scope.Dispose));
                if (!paused) voice.Start(delay);
                return voice.Handle;
            });
        }

        private DynValue CreateBus(string name, Table options, ResourceScope owner)
        {
            Keys(options, "volume", "muted", "parent");
            if (string.IsNullOrWhiteSpace(name) || name.Length > 64 || buses.ContainsKey(name) || buses.Count >= 32)
                throw new ScriptRuntimeException("Invalid or duplicate audio bus name, or bus capacity exceeded.");
            var volume = Optional(options, "volume", 1, 0, 1);
            var muted = OptionalBool(options, "muted", false);
            Bus parent = null;
            if (!options.Get("parent").IsNil())
            {
                if (!buses.TryGetValue(String(options.Get("parent")), out parent) || !parent.Alive) throw new ScriptRuntimeException("Unknown parent audio bus.");
                ExecutionPolicy.RequireOwnership(parent.Scope);
                if (parent.Depth >= 8) throw new ScriptRuntimeException("Audio bus depth exceeded.");
            }
            var scope = owner.CreateChild("audio-bus:" + name);
            try
            {
                var bus = new Bus(this, scope, name, volume, muted, parent);
                buses.Add(name, bus);
                scope.Track(new Cleanup(() => buses.Remove(name)));
                if (parent != null) scope.Track(parent.Scope.TrackDependency(new Cleanup(scope.Dispose)));
                return bus.Handle;
            }
            catch { scope.Dispose(); throw; }
        }

        internal void Poll() { foreach (var bus in buses.Values.ToArray()) bus.Poll(); foreach (var voice in voices.ToArray()) voice.Poll(); }
        public void Dispose()
        {
            try { foreach (var voice in voices.ToArray()) voice.Scope.Dispose(); }
            finally
            {
                try { foreach (var bus in buses.Values.ToArray()) bus.Scope.Dispose(); foreach (var mixer in mixers.Values.ToArray()) mixer.Scope.Dispose(); }
                finally { if (originalVolume.HasValue) AudioListener.volume = originalVolume.Value; if (originalPause.HasValue) AudioListener.pause = originalPause.Value; }
            }
        }

        private sealed class Voice : IDisposable
        {
            private readonly AudioService service;
            private readonly AudioSource source;
            private readonly EntityRecord follow;
            private readonly Bus bus;
            private float volume;
            private bool paused, started, disposed;
            private int startFrame;
            private double loadDeadline;
            private double scheduledStart = -1;
            private double fadeStart;
            private double fadeEnd;
            private float fadeFrom;
            private float fadeTo;
            private bool fading;
            private bool stopAfterFade;
            internal readonly ResourceScope Scope;
            internal ResourceScope.Registration FollowRegistration;
            internal readonly DynValue Handle;
            internal bool Alive => !disposed && !Scope.IsDisposed && source != null && (follow == null || follow.Alive);
            internal Voice(AudioService service, ResourceScope scope, AudioSource source, EntityRecord follow, bool paused, Bus bus, float volume)
            {
                this.bus = bus; this.volume = volume;
                this.service = service; Scope = scope; this.source = source; this.follow = follow; this.paused = paused; started = !paused; startFrame = Time.frameCount; loadDeadline = service.resources.Scheduler.RealTime + 30;
                var table = new Table(service.Script); Handle = DynValue.NewTable(table);
                Bind(table, "isAlive", 1, 1, a => DynValue.NewBoolean(a[0].Type == DataType.Table && a[0].Table == table && Alive));
                void Method(string name, int min, int max, Func<CallbackArguments, DynValue> callback) => Bind(table, name, min + 1, max + 1, a =>
                {
                    if (a[0].Type != DataType.Table || a[0].Table != table || !Alive) throw new ScriptRuntimeException("Expected this live audio voice.");
                    if (!name.StartsWith("get", StringComparison.Ordinal) && name != "stop") ExecutionPolicy.RequireMutation(Scope);
                    return callback(a);
                });
                Method("stop", 0, 0, a => { Scope.CloseFromScript(); return DynValue.Nil; });
                Method("pause", 0, 0, a => { if (scheduledStart >= 0 && AudioSettings.dspTime < scheduledStart) throw new ScriptRuntimeException("Cannot pause a pending DSP start; stop it instead."); if (!paused) { source.Pause(); paused = true; } return DynValue.Nil; });
                Method("resume", 0, 0, a => { if (paused) { if (started) source.UnPause(); else source.Play(); started = true; paused = false; startFrame = Time.frameCount; loadDeadline = service.resources.Scheduler.RealTime + 30; } return DynValue.Nil; });
                Method("getState", 0, 0, a => DynValue.NewString(paused ? "paused" : scheduledStart >= 0 && AudioSettings.dspTime < scheduledStart ? "scheduled" : source.isPlaying ? "playing" : "stopped"));
                Method("getDuration", 0, 0, a => DynValue.NewNumber(source.clip.length));
                Method("getTime", 0, 0, a => DynValue.NewNumber(source.time));
                Method("seek", 1, 1, a => { source.time = Range(a[1], 0, Math.Max(0, source.clip.length - 0.001f)); return DynValue.Nil; });
                Method("getVolume", 0, 0, a => DynValue.NewNumber(this.volume));
                Method("getEffectiveVolume", 0, 0, a => DynValue.NewNumber(source.volume));
                Method("setVolume", 1, 1, a => { this.volume = Range(a[1], 0, 1); fading = false; ApplyVolume(); return DynValue.Nil; });
                Method("setPitch", 1, 1, a => { source.pitch = Range(a[1], 0.01f, 3); return DynValue.Nil; });
                Method("setLoop", 1, 1, a => { source.loop = Boolean(a[1]); return DynValue.Nil; });
                Method("setSpatialBlend", 1, 1, a => { source.spatialBlend = Range(a[1], 0, 1); return DynValue.Nil; });
                Method("setPan", 1, 1, a => { source.panStereo = Range(a[1], -1, 1); return DynValue.Nil; });
                Method("fade", 2, 3, a =>
                {
                    var target = Range(a[1], 0, 1);
                    var duration = Range(a[2], 0.001f, 600);
                    var stop = a.Count == 4 && Boolean(a[3]);
                    fadeFrom = this.volume; fadeTo = target; stopAfterFade = stop;
                    fadeStart = service.resources.Scheduler.RealTime; fadeEnd = fadeStart + duration; fading = true;
                    return DynValue.Nil;
                });
                Method("configureFilters", 1, 1, a => { AudioFilters.Configure(source.gameObject, Table(a[1])); return DynValue.Nil; });
                Method("getSpectrum", 0, 1, a =>
                {
                    var count = a.Count == 2 ? Int(a[1], 64, 2048) : 256;
                    if ((count & (count - 1)) != 0) throw new ScriptRuntimeException("Spectrum size must be a power of two.");
                    var samples = new float[count]; source.GetSpectrumData(samples, 0, FFTWindow.BlackmanHarris);
                    var values = new Table(service.Script);
                    for (var i = 0; i < count; i++) values.Set(i + 1, DynValue.NewNumber(samples[i]));
                    return DynValue.NewTable(values);
                });
                Method("setPosition", 1, 1, a => { if (follow != null) throw new ScriptRuntimeException("This voice follows an entity."); source.transform.position = Vector(a[1]); return DynValue.Nil; });
                ApplyVolume();
            }
            internal void ApplyVolume() { if (source != null) source.volume = volume * (bus?.Gain ?? 1); }
            /// <summary>Schedules relative to the audio DSP clock after the clip lease resolves.</summary>
            internal void Start(float delay)
            {
                if (delay > 0)
                {
                    scheduledStart = AudioSettings.dspTime + delay;
                    source.PlayScheduled(scheduledStart);
                }
                else source.Play();
            }
            internal void Poll()
            {
                if (!Alive) { Scope.Dispose(); return; }
                if (follow != null) source.transform.position = follow.Object.transform.position;
                if (fading)
                {
                    var fraction = Mathf.Clamp01((float)((service.resources.Scheduler.RealTime - fadeStart) / (fadeEnd - fadeStart)));
                    volume = Mathf.Lerp(fadeFrom, fadeTo, fraction);
                    if (fraction >= 1)
                    {
                        fading = false;
                        if (stopAfterFade) { Scope.Dispose(); return; }
                    }
                }
                ApplyVolume();
                if (scheduledStart >= 0)
                {
                    if (AudioSettings.dspTime < scheduledStart) return;
                    scheduledStart = -1; startFrame = Time.frameCount; loadDeadline = service.resources.Scheduler.RealTime + 30;
                }
                if (started && !paused && (!AudioListener.pause || source.ignoreListenerPause) && Time.frameCount > startFrame + 1 && !source.isPlaying)
                {
                    if (source.clip.loadState == AudioDataLoadState.Loading && service.resources.Scheduler.RealTime < loadDeadline) return;
                    Scope.Dispose();
                }
            }
            public void Dispose()
            {
                if (disposed) return; disposed = true;
                FollowRegistration?.Dispose();
                if (source != null) { source.Stop(); source.clip = null; source.outputAudioMixerGroup = null; }
                service.voices.Remove(this);
            }
        }

        /// <summary>Logical game bus multiplying native voice gains; does not modify shared AudioMixer assets.</summary>
        private sealed class Bus
        {
            private readonly AudioService service;
            private float volume, from, to;
            private bool muted, fading;
            private double start, end;
            internal readonly ResourceScope Scope;
            internal readonly DynValue Handle;
            private readonly Bus parent;
            internal int Depth => parent == null ? 1 : parent.Depth + 1;
            internal bool Alive => !Scope.IsDisposed && (parent == null || parent.Alive);
            internal float Gain => !Alive || muted ? 0 : volume * (parent?.Gain ?? 1);

            internal Bus(AudioService service, ResourceScope scope, string name, float volume, bool muted, Bus parent)
            {
                this.service = service; Scope = scope; this.volume = volume; this.muted = muted; this.parent = parent;
                var table = new Table(service.Script); Handle = DynValue.NewTable(table);
                Bind(table, "isAlive", 1, 1, a => DynValue.NewBoolean(a[0].Type == DataType.Table && a[0].Table == table && Alive));
                void Method(string member, int min, int max, Func<CallbackArguments, DynValue> callback) => Bind(table, member, min + 1, max + 1, a =>
                {
                    if (a[0].Type != DataType.Table || a[0].Table != table || !Alive) throw new ScriptRuntimeException("Expected this live bus.");
                    if (!member.StartsWith("get", StringComparison.Ordinal) && member != "close") ExecutionPolicy.RequireMutation(scope);
                    return callback(a);
                });
                Method("getName", 0, 0, a => DynValue.NewString(name));
                Method("getVolume", 0, 0, a => DynValue.NewNumber(this.volume));
                Method("getEffectiveGain", 0, 0, a => DynValue.NewNumber(Gain));
                Method("getParent", 0, 0, a => parent?.Handle ?? DynValue.Nil);
                Method("getMuted", 0, 0, a => DynValue.NewBoolean(this.muted));
                Method("setVolume", 1, 1, a => { this.volume = Range(a[1], 0, 1); fading = false; Refresh(); return DynValue.Nil; });
                Method("setMuted", 1, 1, a => { this.muted = Boolean(a[1]); Refresh(); return DynValue.Nil; });
                Method("fade", 2, 2, a =>
                {
                    to = Range(a[1], 0, 1);
                    var duration = Range(a[2], 0.001f, 600);
                    from = this.volume; start = service.resources.Scheduler.RealTime; end = start + duration; fading = true;
                    return DynValue.Nil;
                });
                Method("close", 0, 0, a => { scope.CloseFromScript(); return DynValue.Nil; });
            }
            private void Refresh() { foreach (var voice in service.voices) voice.ApplyVolume(); }
            internal void Poll()
            {
                if (!fading) return;
                var fraction = Mathf.Clamp01((float)((service.resources.Scheduler.RealTime - start) / (end - start)));
                volume = Mathf.Lerp(from, to, fraction); fading = fraction < 1;
            }
        }

        private sealed class Mixer : IDisposable
        {
            private readonly AudioService service;
            private readonly AudioMixer native;
            private readonly Dictionary<string, float> baseline = new Dictionary<string, float>(StringComparer.Ordinal);
            internal readonly ResourceScope Scope;
            internal readonly DynValue Handle;
            private bool disposed;
            internal Mixer(AudioService service, ResourceScope scope, AudioMixer native)
            {
                this.service = service; Scope = scope; this.native = native;
                var table = new Table(service.Script); Handle = DynValue.NewTable(table);
                void Method(string name, int min, int max, Func<CallbackArguments, DynValue> callback) => Bind(table, name, min + 1, max + 1, a =>
                {
                    if (a[0].Type != DataType.Table || a[0].Table != table || disposed || Scope.IsDisposed || native == null) throw new ScriptRuntimeException("Expected this live mixer.");
                    if (name == "set" || name == "transition") ExecutionPolicy.RequireGlobalMutation("Audio.mixer." + name);
                    return callback(a);
                });
                Method("get", 1, 1, a => native.GetFloat(String(a[1]), out var value) ? DynValue.NewNumber(value) : DynValue.Nil);
                Method("set", 2, 2, a =>
                {
                    var parameter = String(a[1]); var value = Range(a[2], -100000, 100000);
                    if (!native.GetFloat(parameter, out var original)) throw new ScriptRuntimeException("Unknown exposed mixer parameter.");
                    if (!baseline.ContainsKey(parameter) && baseline.Count >= 128) throw new ScriptRuntimeException("Mixer parameter capacity exceeded.");
                    if (!native.SetFloat(parameter, value)) throw new ScriptRuntimeException("Mixer rejected parameter.");
                    if (!baseline.ContainsKey(parameter)) baseline.Add(parameter, original);
                    return DynValue.Nil;
                });
                Method("transition", 2, 2, a =>
                {
                    var snapshot = native.FindSnapshot(String(a[1])) ?? throw new ScriptRuntimeException("Unknown mixer snapshot.");
                    snapshot.TransitionTo(Range(a[2], 0, 600)); return DynValue.Nil;
                });
                Method("dispose", 0, 0, a => { Scope.CloseFromScript(); return DynValue.Nil; });
            }
            public void Dispose()
            {
                if (disposed) return; disposed = true;
                if (native != null) foreach (var pair in baseline) native.SetFloat(pair.Key, pair.Value);
                service.mixers.Remove(native);
            }
        }
    }
}
