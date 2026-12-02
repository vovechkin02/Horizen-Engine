using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Horizen.Networking.Scripting
{
    /// <summary>Verifies short-lived, audience-bound credentials from a trusted external identity issuer.</summary>
    internal sealed class SignedAdmissionTickets : IDisposable
    {
        internal const int MaximumLength = 384;
        private const int Capacity = 4096;
        private static readonly Regex Subject = new Regex(@"\A[A-Za-z0-9_.:@-]{1,128}\z", RegexOptions.CultureInvariant);
        private static readonly Regex Audience = new Regex(@"\A[A-Za-z0-9_.:-]{16,96}\z", RegexOptions.CultureInvariant);
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly byte[] key;
        private readonly string audience;
        private readonly Dictionary<string, long> consumed = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly HashSet<string> revoked = new HashSet<string>(StringComparer.Ordinal);
        private bool disposed, revocationOverflow;
        private long observedNow;

        internal SignedAdmissionTickets(string encodedKey, string audience)
        {
            if (!Audience.IsMatch(audience ?? "")) throw new ArgumentException("Expected a unique deployment audience (16–96 ASCII characters).");
            key = Decode(encodedKey, 32);
            if (key.Length != 32) { Array.Clear(key, 0, key.Length); throw new ArgumentException("Expected a 32-byte issuer key encoded as unpadded base64url."); }
            this.audience = audience;
        }

        internal static bool IsSigned(string value) => value != null && value.StartsWith("hz1.", StringComparison.Ordinal);

        internal static bool IsTransportToken(string value) => IsSigned(value) && value.Length <= MaximumLength && value.All(c => c >= 33 && c <= 126);

        /// <summary>Validates and consumes a credential atomically after the caller checks live subject eligibility.</summary>
        internal bool TryConsume(string token, long now, Func<string, bool> eligible, out string subject)
        {
            subject = null;
            if (disposed || revocationOverflow || !IsTransportToken(token)) return false;
            now = Math.Max(now, observedNow); observedNow = now;
            try
            {
                var parts = token.Split('.');
                if (parts.Length != 5 || parts[0] != "hz1" || !long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var expires) ||
                    expires.ToString(CultureInfo.InvariantCulture) != parts[2] || expires <= now || expires - now > 120) return false;
                var identity = Utf8.GetString(Decode(parts[1], 128));
                if (!Subject.IsMatch(identity) || revoked.Contains(identity) || Decode(parts[3], 16).Length != 16) return false;
                var signature = Decode(parts[4], 32);
                if (signature.Length != 32) return false;
                using var hmac = new HMACSHA256(key);
                var expected = hmac.ComputeHash(Utf8.GetBytes(audience + "\n" + string.Join(".", parts.Take(4))));
                var difference = 0;
                for (var i = 0; i < expected.Length; i++) difference |= expected[i] ^ signature[i];
                if (difference != 0 || !eligible(identity)) return false;
                foreach (var pair in consumed.Where(pair => pair.Value <= now).ToArray()) consumed.Remove(pair.Key);
                if (consumed.Count >= Capacity || consumed.ContainsKey(parts[3])) return false;
                consumed.Add(parts[3], expires);
                subject = identity;
                return true;
            }
            catch (ArgumentException) { return false; }
            catch (FormatException) { return false; }
        }

        internal bool Revoke(string subject)
        {
            if (disposed) return false;
            if (revoked.Count >= Capacity && !revoked.Contains(subject)) { revocationOverflow = true; return true; }
            return revoked.Add(subject);
        }

        private static byte[] Decode(string value, int limit)
        {
            if (string.IsNullOrEmpty(value) || value.Length > (limit * 4 + 2) / 3 || value.Any(c => !(c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '-' || c == '_'))) throw new FormatException("Invalid base64url field.");
            var padded = value.Replace('-', '+').Replace('_', '/');
            var bytes = Convert.FromBase64String(padded.PadRight((padded.Length + 3) / 4 * 4, '='));
            if (bytes.Length > limit || Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_') != value) throw new FormatException("Noncanonical base64url field.");
            return bytes;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true; Array.Clear(key, 0, key.Length); consumed.Clear(); revoked.Clear();
        }
    }
}
