using System;
using System.Collections.Generic;
using UnityEngine;

namespace Horizen.Networking.Characters
{
    /// <summary>Bounded cosmetic input replay. Never changes the native simulation or a NetworkObject transform.</summary>
    internal sealed class ControlPrediction
    {
        private readonly List<Sample> pending = new List<Sample>(16);
        private ulong acknowledged, lastSent;
        private double receivedAt;
        private Vector3 position;
        private Quaternion rotation;
        private bool initialized;
        internal const double Horizon = 0.15;
        internal Vector3 RenderPosition { get; private set; }
        internal Quaternion Rotation => rotation;
        internal int PendingCount => pending.Count;
        internal ulong Acknowledged => acknowledged;
        internal bool Ready => initialized;
        internal bool Fresh(double now) => initialized && now - receivedAt <= 0.5;
        internal float Speed = 5;
        internal float MaximumOffset = 1;
        internal float CorrectionRate = 18;

        internal void Reset()
        {
            pending.Clear(); acknowledged = lastSent = 0; initialized = false;
            receivedAt = 0; position = RenderPosition = Vector3.zero; rotation = Quaternion.identity;
        }

        internal void Record(ulong sequence, Vector2 input, Vector3? look, double now)
        {
            if (sequence <= lastSent) return;
            lastSent = sequence;
            if (pending.Count == 16) pending.RemoveAt(0);
            pending.Add(new Sample(sequence, Vector2.ClampMagnitude(input, 1), look, now));
        }

        internal bool Accept(ulong sequence, Vector3 next, Quaternion orientation, double now)
        {
            if (sequence < acknowledged || sequence > lastSent) return false;
            var snap = !initialized || (next - position).sqrMagnitude > 9;
            acknowledged = sequence; receivedAt = now;
            pending.RemoveAll(value => value.Sequence <= sequence);
            if (snap) { pending.Clear(); RenderPosition = next; }
            initialized = true; position = next; rotation = orientation;
            return true;
        }

        internal Vector3 Evaluate(double now, float delta)
        {
            if (!initialized) return Vector3.zero;
            var offset = Vector3.zero;
            if (now - receivedAt <= 0.35)
            {
                for (var i = 0; i < pending.Count; i++)
                {
                    var sample = pending[i];
                    var end = i + 1 < pending.Count ? pending[i + 1].At : now;
                    var start = Math.Max(sample.At, now - Horizon);
                    var seconds = Math.Max(0, Math.Min(end, now) - start);
                    var up = rotation * Vector3.up;
                    var forward = Vector3.ProjectOnPlane(sample.Look ?? rotation * Vector3.forward, up);
                    if (forward.sqrMagnitude < 0.0001f) forward = rotation * Vector3.forward;
                    var basis = Quaternion.LookRotation(forward, up);
                    offset += basis * new Vector3(sample.Input.x, 0, sample.Input.y) * (Speed * (float)seconds);
                }
            }
            var desired = position + Vector3.ClampMagnitude(offset, MaximumOffset);
            RenderPosition = Vector3.Lerp(RenderPosition, desired, 1 - Mathf.Exp(-CorrectionRate * Mathf.Clamp(delta, 0, 0.1f)));
            RenderPosition = position + Vector3.ClampMagnitude(RenderPosition - position, MaximumOffset);
            return RenderPosition;
        }

        private readonly struct Sample
        {
            internal readonly ulong Sequence;
            internal readonly Vector2 Input;
            internal readonly Vector3? Look;
            internal readonly double At;
            internal Sample(ulong sequence, Vector2 input, Vector3? look, double at) { Sequence = sequence; Input = input; Look = look; At = at; }
        }
    }
}
