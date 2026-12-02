using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Entities;
using Horizen.Lifetimes;
using MoonSharp.Interpreter;
using UnityEngine;
using UnityEngine.Playables;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Gameplay.Animation
{
    internal sealed partial class PlayableService
    {
        private sealed class MarkerSpec
        {
            internal string Name;
            internal double Time;
        }

        private sealed class TimelineClipSpec
        {
            internal int Asset;
            internal double Start, Duration, ClipIn, Speed, EaseIn, EaseOut, BlendIn, BlendOut;
        }

        private sealed class TimelineTrackSpec
        {
            internal string Name;
            internal bool Audio;
            internal TimelineClipSpec[] Clips;
        }

        private static Type TimelineType(string name) => Type.GetType("UnityEngine.Timeline." + name + ", Unity.Timeline");

        private void RegisterTimelineAuthoring(Table module)
        {
            Bind(module, "supportsAuthoring", 0, 0, a => DynValue.NewBoolean(TimelineType("TimelineAsset") != null && TimelineType("AnimationTrack") != null && TimelineType("AudioTrack") != null));
            Bind(module, "author", 2, 2, a => AuthorTimeline(entities.Resolve(a[0]), Table(a[1])));
        }

        private static void SetClipDuration(object clip, string name, double duration)
        {
            if (duration <= 0) return;
            var property = clip.GetType().GetProperty(name);
            if (property?.GetSetMethod() == null) throw new NotSupportedException("Installed Timeline does not expose " + name + " authoring.");
            property.SetValue(clip, duration);
            if (Math.Abs((double)property.GetValue(clip) - duration) > 0.0001) throw new InvalidOperationException("Native Timeline rejected " + name + ".");
        }

        /// <summary>Creates private native Timeline assets using a fixed optional-package API, never arbitrary reflection.</summary>
        private DynValue AuthorTimeline(EntityRecord entity, Table options)
        {
            Check(entity); ExecutionPolicy.RequireAllocation(entity.Scope);
            if (directors.Contains(entity) || entity.Object.GetComponent<PlayableDirector>() != null) throw new InvalidOperationException("Entity already has a director.");
            var assetType = TimelineType("TimelineAsset") ?? throw new NotSupportedException("Timeline package is not installed.");
            var trackType = TimelineType("TrackAsset") ?? throw new NotSupportedException("Timeline TrackAsset is unavailable.");
            var animationType = TimelineType("AnimationTrack") ?? throw new NotSupportedException("Timeline AnimationTrack is unavailable.");
            var audioType = TimelineType("AudioTrack") ?? throw new NotSupportedException("Timeline AudioTrack is unavailable.");
            var createTrack = assetType.GetMethod("CreateTrack", new[] { typeof(Type), trackType, typeof(string) }) ?? throw new NotSupportedException("Timeline CreateTrack API unavailable.");
            var createAnimation = animationType.GetMethod("CreateClip", new[] { typeof(AnimationClip) }) ?? throw new NotSupportedException("Timeline animation clip API unavailable.");
            var createAudio = audioType.GetMethod("CreateClip", new[] { typeof(AudioClip) }) ?? throw new NotSupportedException("Timeline audio clip API unavailable.");
            Keys(options, "tracks", "markers");
            var requests = new List<(string Address, string Type)>();
            var rows = Dense(options.Get("tracks"), 1, 8);
            var tracks = new TimelineTrackSpec[rows.Length];
            var names = new HashSet<string>(StringComparer.Ordinal);
            double end = 0;
            for (var i = 0; i < rows.Length; i++)
            {
                var row = Table(rows.Get(i + 1)); Keys(row, "name", "type", "clips");
                var name = StateName(row.Get("name")); var kind = String(row.Get("type"));
                if (!names.Add(name) || kind != "animation" && kind != "audio") throw new ArgumentException("Duplicate track or unsupported type.");
                var clips = Dense(row.Get("clips"), 1, 16);
                var track = new TimelineTrackSpec { Name = name, Audio = kind == "audio", Clips = new TimelineClipSpec[clips.Length] };
                for (var j = 0; j < clips.Length; j++)
                {
                    var clip = Table(clips.Get(j + 1)); Keys(clip, "address", "start", "duration", "clipIn", "speed", "easeIn", "easeOut");
                    var spec = new TimelineClipSpec { Asset = requests.Count, Start = Range(clip.Get("start"), 0, 3600), Duration = Range(clip.Get("duration"), 0.01f, 3600), ClipIn = Optional(clip, "clipIn", 0, 0, 3600), Speed = Optional(clip, "speed", 1, 0.01f, 8) };
                    spec.EaseIn = Optional(clip, "easeIn", 0, 0, (float)spec.Duration);
                    spec.EaseOut = Optional(clip, "easeOut", 0, 0, (float)spec.Duration);
                    if (spec.EaseIn + spec.EaseOut > spec.Duration) throw new ArgumentException("Clip easing exceeds duration.");
                    end = Math.Max(end, spec.Start + spec.Duration);
                    if (end > 3600) throw new ArgumentException("Timeline duration exceeds one hour.");
                    if (requests.Count >= 64) throw new ArgumentException("Timeline clip capacity exceeded.");
                    requests.Add((String(clip.Get("address")), track.Audio ? "audio" : "animationClip"));
                    track.Clips[j] = spec;
                }
                // Only adjacent, noncontained overlaps are supported; no three-way mix.
                var sorted = track.Clips.OrderBy(clip => clip.Start).ToArray();
                for (var j = 1; j < sorted.Length; j++)
                {
                    var prior = sorted[j - 1]; var next = sorted[j];
                    var overlap = prior.Start + prior.Duration - next.Start;
                    if (overlap <= 0) continue;
                    if (next.Start <= prior.Start || next.Start + next.Duration <= prior.Start + prior.Duration || j > 1 && sorted[j - 2].Start + sorted[j - 2].Duration > next.Start)
                        throw new ArgumentException("Timeline permits only noncontained adjacent two-clip overlaps.");
                    if (prior.EaseOut != 0 || next.EaseIn != 0) throw new ArgumentException("Do not combine overlap and easing at the same clip edge.");
                    prior.BlendOut = overlap; next.BlendIn = overlap;
                }
                foreach (var clip in sorted)
                    if (Math.Max(clip.EaseIn, clip.BlendIn) + Math.Max(clip.EaseOut, clip.BlendOut) > clip.Duration + 0.000001) throw new ArgumentException("Combined clip blend durations exceed clip length.");
                tracks[i] = track;
            }
            var markers = options.Get("markers").IsNil() ? new Table(script) : Dense(options.Get("markers"), 0, 64);
            var events = new MarkerSpec[markers.Length];
            for (var i = 0; i < events.Length; i++)
            {
                var marker = Table(markers.Get(i + 1)); Keys(marker, "name", "time");
                events[i] = new MarkerSpec { Name = StateName(marker.Get("name")), Time = Range(marker.Get("time"), 0.001f, (float)end) };
            }
            events = events.OrderBy(marker => marker.Time).ToArray();
            return resources.Load(entity.Scope, "runtime-timeline", requests, (lifetime, values) =>
            {
                Check(entity);
                if (directors.Contains(entity) || entity.Object.GetComponent<PlayableDirector>() != null) throw new InvalidOperationException("Entity acquired a director during loading.");
                var asset = (PlayableAsset)ScriptableObject.CreateInstance(assetType);
                lifetime.Track(new Lifetime(() => Destroy(asset)));
                foreach (var track in tracks)
                {
                    var nativeTrack = (ScriptableObject)createTrack.Invoke(asset, new object[] { track.Audio ? audioType : animationType, null, track.Name });
                    lifetime.Track(new Lifetime(() => Destroy(nativeTrack)));
                    foreach (var clip in track.Clips)
                    {
                        var source = values[clip.Asset];
                        double length;
                        if (track.Audio && source is AudioClip audio) length = audio.length;
                        else if (!track.Audio && source is AnimationClip animation && !animation.legacy) length = animation.length;
                        else throw new ArgumentException("Invalid Timeline clip type.");
                        if (clip.ClipIn + clip.Duration * clip.Speed > length + 0.001) throw new ArgumentException("Timeline clip exceeds source duration.");
                        var nativeClip = (track.Audio ? createAudio : createAnimation).Invoke(nativeTrack, new[] { source });
                        var type = nativeClip.GetType();
                        var playableAsset = type.GetProperty("asset")?.GetValue(nativeClip) as ScriptableObject;
                        if (playableAsset == null || ReferenceEquals(playableAsset, source)) throw new InvalidOperationException("Timeline did not create an independent clip asset.");
                        lifetime.Track(new Lifetime(() => Destroy(playableAsset)));
                        type.GetProperty("start").SetValue(nativeClip, clip.Start);
                        type.GetProperty("clipIn").SetValue(nativeClip, clip.ClipIn);
                        type.GetProperty("timeScale").SetValue(nativeClip, clip.Speed);
                        type.GetProperty("duration").SetValue(nativeClip, clip.Duration);
                        SetClipDuration(nativeClip, "easeInDuration", clip.EaseIn);
                        SetClipDuration(nativeClip, "easeOutDuration", clip.EaseOut);
                        SetClipDuration(nativeClip, "blendInDuration", clip.BlendIn);
                        SetClipDuration(nativeClip, "blendOutDuration", clip.BlendOut);
                    }
                }
                return OpenDirector(entity, lifetime, asset, events);
            });
        }
    }
}
