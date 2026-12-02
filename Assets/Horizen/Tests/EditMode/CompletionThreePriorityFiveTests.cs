using System;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;

namespace Horizen.Tests
{
    /// <summary>Deterministic credential, input replay and historical targeting contracts independent of native transport.</summary>
    public sealed class CompletionThreePriorityFiveTests
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        private static Type RuntimeType(string name) => typeof(GameApplication).Assembly.GetType("Horizen.Networking." + name, true);
        private static object New(Type type, params object[] args) => Activator.CreateInstance(type, Instance | BindingFlags.Public, null, args, null);
        private static object Call(object instance, string method, params object[] args) => instance.GetType().GetMethod(method, Instance).Invoke(instance, args);
        private static object Property(object instance, string name) => instance.GetType().GetProperty(name, Instance).GetValue(instance);
        private static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        private static readonly byte[] Key = Enumerable.Range(0, 32).Select(value => (byte)value).ToArray();
        private const string Audience = "test-deployment-0001";
        private const long Now = 2000000000;

        private static string Ticket(string subject, long expires, byte nonce, string audience = Audience)
        {
            var body = "hz1." + Encode(Encoding.UTF8.GetBytes(subject)) + "." + expires.ToString(System.Globalization.CultureInfo.InvariantCulture) + "." + Encode(Enumerable.Repeat(nonce, 16).ToArray());
            using var hmac = new HMACSHA256(Key);
            return body + "." + Encode(hmac.ComputeHash(Encoding.UTF8.GetBytes(audience + "\n" + body)));
        }

        private static bool Consume(object verifier, string ticket, long now, bool eligible, out string subject)
        {
            var args = new object[] { ticket, now, new Func<string, bool>(_ => eligible), null };
            var accepted = (bool)Call(verifier, "TryConsume", args);
            subject = (string)args[3];
            return accepted;
        }

        [Test]
        public void SignedCredentialsRejectWrongAudienceExpiryTamperReplayAndLiveDuplicate()
        {
            using var verifier = (IDisposable)New(RuntimeType("Scripting.SignedAdmissionTickets"), Encode(Key), Audience);
            var token = Ticket("player:123", Now + 60, 1);
            Assert.That(Consume(verifier, token, Now, false, out _), Is.False);
            Assert.That(Consume(verifier, token, Now, true, out var subject), Is.True);
            Assert.That(subject, Is.EqualTo("player:123"));
            Assert.That(Consume(verifier, token, Now, true, out _), Is.False);
            Assert.That(Consume(verifier, Ticket("other", Now + 60, 1), Now, true, out _), Is.False);
            Assert.That(Consume(verifier, Ticket("other", Now + 60, 2, "other-deployment-0001"), Now, true, out _), Is.False);
            Assert.That(Consume(verifier, Ticket("other", Now, 3), Now, true, out _), Is.False);
            Assert.That(Consume(verifier, Ticket("other", Now + 121, 4), Now, true, out _), Is.False);
            var valid = Ticket("other", Now + 60, 5);
            Assert.That(Consume(verifier, valid.Substring(0, valid.Length - 1) + "!", Now, true, out _), Is.False);
            Assert.That(Consume(verifier, valid, Now, true, out _), Is.True);
            Assert.That(Consume(verifier, Ticket("player:123", Now + 60, 6), Now, true, out _), Is.True);
            Assert.That(Call(verifier, "Revoke", "player:123"), Is.True);
            Assert.That(Consume(verifier, Ticket("player:123", Now + 60, 7), Now, true, out _), Is.False);
        }

        [Test]
        public void PythonIssuerKnownVectorMatchesNativeVerifier()
        {
            using var verifier = (IDisposable)New(RuntimeType("Scripting.SignedAdmissionTickets"), Encode(Key), Audience);
            Assert.That(Consume(verifier, "hz1.cGxheWVyOjEyMw.2000000060.AAECAwQFBgcICQoLDA0ODw.rI8RIy_C9OjuDu4WPorzf2mquLS1UH--tdtfu0XvfJE", Now, true, out var subject), Is.True);
            Assert.That(subject, Is.EqualTo("player:123"));
        }

        [Test]
        public void ClockRollbackCannotReviveConsumedOrExpiredCredentials()
        {
            using var verifier = (IDisposable)New(RuntimeType("Scripting.SignedAdmissionTickets"), Encode(Key), Audience);
            var old = Ticket("old", Now + 10, 1);
            Assert.That(Consume(verifier, old, Now, true, out _), Is.True);
            Assert.That(Consume(verifier, Ticket("next", Now + 80, 2), Now + 20, true, out _), Is.True);
            Assert.That(Consume(verifier, old, Now, true, out _), Is.False);
            Assert.That(Consume(verifier, Ticket("expired", Now + 15, 3), Now, true, out _), Is.False);
        }

        [Test]
        public void PredictionAcknowledgesOnlySentInputsAndBoundsCosmeticDisplacement()
        {
            var prediction = New(RuntimeType("Characters.ControlPrediction"));
            Assert.That(Call(prediction, "Accept", 0UL, Vector3.zero, Quaternion.identity, 1d), Is.True);
            Call(prediction, "Record", 1UL, new Vector2(0, 1), null, 1d);
            var position = (Vector3)Call(prediction, "Evaluate", 1.1d, 0.1f);
            Assert.That(position.z, Is.GreaterThan(0));
            Assert.That(position.magnitude, Is.LessThanOrEqualTo(1));
            Assert.That(Call(prediction, "Accept", 2UL, Vector3.zero, Quaternion.identity, 1.1d), Is.False);
            Assert.That(Call(prediction, "Accept", 1UL, new Vector3(0, 0, 0.2f), Quaternion.identity, 1.2d), Is.True);
            Assert.That(Property(prediction, "PendingCount"), Is.EqualTo(0));
            Assert.That(Call(prediction, "Accept", 0UL, Vector3.zero, Quaternion.identity, 1.3d), Is.False);
            Assert.That(Call(prediction, "Fresh", 2d), Is.False);
            Call(prediction, "Record", 2UL, Vector2.one, null, 2d);
            Assert.That(Call(prediction, "Accept", 2UL, new Vector3(10, 0, 0), Quaternion.identity, 2d), Is.True);
            Assert.That(Property(prediction, "RenderPosition"), Is.EqualTo(new Vector3(10, 0, 0)));
            Call(prediction, "Reset");
            Assert.That(Property(prediction, "Ready"), Is.False);
        }

        [Test]
        public void HistoryInterpolatesOnlyWithinGenerationAndClearsTeleportDiscontinuities()
        {
            var type = RuntimeType("Characters.RecipePoseHistory");
            var track = New(type); var sample = type.GetNestedType("Sample", BindingFlags.NonPublic);
            void Add(double time, Vector3 position, ulong generation) => Call(track, "Add", New(sample, time, position, position, Vector3.forward, generation));
            Add(1d, Vector3.zero, 1); Add(1.1d, Vector3.right, 1);
            var args = new object[] { 1.05d, null };
            Assert.That(Call(track, "TrySample", args), Is.True);
            Assert.That(((Vector3)sample.GetField("Center", Instance).GetValue(args[1])).x, Is.EqualTo(0.5f).Within(0.001f));
            Add(1.2d, Vector3.right, 2);
            Assert.That(Call(track, "TrySample", 1.15d, null), Is.False);
            Add(1.3d, Vector3.right * 10, 2);
            Assert.That(Call(track, "TrySample", 1.2d, null), Is.False);
            Assert.That(Call(track, "TrySample", 1.5d, null), Is.False);
            var intersect = type.GetMethod("Intersect", BindingFlags.Static | BindingFlags.NonPublic);
            var hit = new object[] { Vector3.zero, Vector3.forward, Vector3.forward * 5, 0.5f, 10f, 0f };
            Assert.That(intersect.Invoke(null, hit), Is.True);
            Assert.That(hit[5], Is.EqualTo(4.5f).Within(0.001f));
            hit[2] = Vector3.right * 5;
            Assert.That(intersect.Invoke(null, hit), Is.False);
        }

        [Test]
        public void PredictionOptionsValidateWithoutNativeSessionAndPriorManifestLoads()
        {
            Assert.DoesNotThrow(() => GameManifest.Parse(GameManifestTests.ValidJson.Replace("0.1.0", "0.19.24")));
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                assert(Network.Control.configurePrediction({enabled=true,speed=5,maxOffset=1,visual=true}))
                assert(Network.Control.getPredictedView()==nil)
                assert(not pcall(Network.Control.configurePrediction,{enabled=true,speed=13}))
                assert(not pcall(Network.Control.configurePrediction,{enabled=true,maxOffset=2}))
                assert(not pcall(Network.Control.configurePrediction,{enabled=true,correctionRate=1}))
                assert(not pcall(Network.Control.queryHistory,'0',0.1,10))
                assert(not pcall(Network.Control.enableReconnect,'0',10))
            end}", "Test", true);
            for (var i = 0; i < 30 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
