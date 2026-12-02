using System;
using Horizen.Networking.Characters;
using MoonSharp.Interpreter;
using Unity.Netcode;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using Kind = Horizen.Networking.Scripting.NetworkWireCodec.Kind;
using Packet = Horizen.Networking.Scripting.NetworkWireCodec.Packet;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        private readonly ControlPrediction prediction = new ControlPrediction();
        private bool predictionEnabled, predictionVisual;
        private ulong localPoseSequence;
        private NetworkRecipeProxy predictedProxy;

        private void RegisterResponsiveness(Table module)
        {
            Bind(module, "configurePrediction", 1, 1, a =>
            {
                var options = Table(a[0]); ControlIntentPolicy.Keys(options, "enabled", "speed", "maxOffset", "correctionRate", "visual");
                var enabled = Boolean(options.Get("enabled"));
                var speed = options.Get("speed").IsNil() ? 5 : Gameplay.StageNineValues.Positive(options.Get("speed"), 12);
                var offset = options.Get("maxOffset").IsNil() ? 1 : Gameplay.StageNineValues.Positive(options.Get("maxOffset"), 1.5f);
                var correction = options.Get("correctionRate").IsNil() ? 18 : Gameplay.StageNineValues.Positive(options.Get("correctionRate"), 40);
                if (correction < 5) throw new ArgumentException("Correction rate must be at least five.");
                var visual = !options.Get("visual").IsNil() && Boolean(options.Get("visual"));
                ResetPrediction(); predictionEnabled = enabled; predictionVisual = visual;
                prediction.Speed = speed; prediction.MaximumOffset = offset; prediction.CorrectionRate = correction;
                // Preserve the current send sequence so acknowledgements remain meaningful when enabled mid-grant.
                if (localInputSequence != 0) prediction.Record(localInputSequence, Vector2.zero, null, scheduler.RealTime);
                return DynValue.True;
            });
            Bind(module, "getPredictedView", 0, 0, a =>
            {
                if (!PredictionReady()) return DynValue.Nil;
                return Row(("position", Vector(script, prediction.RenderPosition)), ("rotation", Rotation(script, prediction.Rotation)),
                    ("acknowledged", Id(prediction.Acknowledged)), ("pending", DynValue.NewNumber(prediction.PendingCount)));
            });
            RegisterHistory(module);
        }

        private bool PredictionReady() => predictionEnabled && prediction.Fresh(scheduler.RealTime) && localHasControl && manager != null && !manager.IsServer && manager.IsClient && wireReady && TryFind(localControlledId, out var target) && target.GetComponent<NetworkRecipeProxy>() != null;

        private void ResetPrediction()
        {
            if (predictedProxy != null) predictedProxy.ClearPrediction();
            predictedProxy = null; prediction.Reset(); localPoseSequence = 0;
        }

        private void PollPrediction()
        {
            if (!PredictionReady())
            {
                if (predictedProxy != null) predictedProxy.ClearPrediction();
                predictedProxy = null;
                return;
            }
            if (!TryFind(localControlledId, out var target)) return;
            var proxy = target.GetComponent<NetworkRecipeProxy>();
            if (predictedProxy != null && predictedProxy != proxy) predictedProxy.ClearPrediction();
            var position = prediction.Evaluate(scheduler.RealTime, Time.unscaledDeltaTime);
            predictedProxy = proxy;
            if (predictionVisual) proxy.SetPrediction(position, prediction.MaximumOffset);
            else proxy.ClearPrediction();
        }

        private void SendControlPose(ControlAssignment assignment)
        {
            if (scheduler.RealTime < assignment.NextPose || !TryGetRecipeSimulation(assignment.Object, out _)) return;
            assignment.NextPose = scheduler.RealTime + 0.1;
            var native = RequireControlledNative(assignment.Object);
            try { SendTransient(assignment.Peer, Kind.ControlPose, checked(++assignment.PoseSequence), "", Row(
                ("generation", Id(assignment.Generation)), ("inputSequence", Id(assignment.AcceptedSequence)),
                ("position", Vector(script, native.transform.position)), ("rotation", Rotation(script, native.transform.rotation)))); }
            catch (Exception) { WarnWire("Transient control pose send failed."); }
        }

        private void ReceiveControlPose(ulong sender, Packet packet)
        {
            if (!predictionEnabled || manager.IsServer || !manager.IsClient || sender != NetworkManager.ServerClientId || !localHasControl || packet.Id == 0 || packet.Id <= localPoseSequence || packet.Name != "") return;
            var row = Table(packet.Value); ControlIntentPolicy.Keys(row, "generation", "inputSequence", "position", "rotation");
            if (ParseId(row.Get("generation")) != localControlGeneration) return;
            var sequence = ParseId(row.Get("inputSequence"));
            if (sequence > localInputSequence) return;
            if (prediction.Accept(sequence, Vector(row.Get("position")), Rotation(row.Get("rotation")), scheduler.RealTime)) localPoseSequence = packet.Id;
        }
    }
}
