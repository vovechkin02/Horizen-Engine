using System;
using System.Collections.Generic;
using UnityEngine;

namespace Horizen.Networking.Characters
{
    /// <summary>Short server-local history; samples are discarded across discontinuities and never applied to native objects.</summary>
    internal sealed class RecipePoseHistory
    {
        private readonly List<Sample> samples = new List<Sample>(12);
        internal readonly struct Sample
        {
            internal readonly double Time;
            internal readonly Vector3 Center, Origin, Direction;
            internal readonly ulong Generation;
            internal Sample(double time, Vector3 center, Vector3 origin, Vector3 direction, ulong generation)
            { Time = time; Center = center; Origin = origin; Direction = direction; Generation = generation; }
        }

        internal void Add(Sample sample)
        {
            if (samples.Count != 0)
            {
                var prior = samples[samples.Count - 1];
                if (sample.Time <= prior.Time) return;
                if (sample.Time - prior.Time > 0.15 || (sample.Center - prior.Center).sqrMagnitude > 4) samples.Clear();
            }
            if (samples.Count == 12) samples.RemoveAt(0);
            samples.Add(sample);
        }

        internal bool TrySample(double time, out Sample result)
        {
            result = default;
            if (samples.Count == 0 || time < samples[0].Time || time > samples[samples.Count - 1].Time + 0.075) return false;
            for (var i = 1; i < samples.Count; i++)
            {
                var left = samples[i - 1]; var right = samples[i];
                if (time > right.Time) continue;
                if (left.Generation != right.Generation) return false;
                var t = (float)((time - left.Time) / (right.Time - left.Time));
                result = new Sample(time, Vector3.Lerp(left.Center, right.Center, t), Vector3.Lerp(left.Origin, right.Origin, t), Vector3.Slerp(left.Direction, right.Direction, t), left.Generation);
                return true;
            }
            result = samples[samples.Count - 1]; return true;
        }

        internal static bool Intersect(Vector3 origin, Vector3 direction, Vector3 center, float radius, float range, out float distance)
        {
            distance = 0;
            var delta = center - origin;
            var projected = Vector3.Dot(delta, direction);
            var perpendicular = delta.sqrMagnitude - projected * projected;
            var squared = radius * radius;
            if (perpendicular > squared) return false;
            var chord = Mathf.Sqrt(Mathf.Max(0, squared - perpendicular));
            if (projected + chord < 0) return false;
            distance = Mathf.Max(0, projected - chord);
            return distance <= range;
        }
    }
}
