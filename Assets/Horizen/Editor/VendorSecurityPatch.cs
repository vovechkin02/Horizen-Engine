using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Horizen.Editor
{
    /// <summary>Exact-source, opt-in server-authoritative hardening for two reviewed GreedyVox 1.0.3 ingress sites.</summary>
    internal static class VendorSecurityPatch
    {
        private const string CharacterPath = "Runtime/Scripts/Character/NetCodeCharacter.cs";
        private const string LookPath = "Runtime/Scripts/Character/NetCodeLookSource.cs";
        private const string CharacterBlob = "06b745f4f620921566f5b21527eb7601a809eda3";
        private const string LookBlob = "30d0672097260924a0ea348cd93ba063e3ce51ec";

        internal static void ValidateSource(string root)
        {
            RequireBlob(Path.Combine(root, CharacterPath), CharacterBlob);
            RequireBlob(Path.Combine(root, LookPath), LookBlob);
        }

        /// <summary>Only writes to the unpublished staging directory; both files must match the inspected revision.</summary>
        internal static void Apply(string staging)
        {
            ValidateSource(staging);
            Replace(Path.Combine(staging, CharacterPath),
                "private void PushRigidbodyRpc(NetworkObjectReference rigidbodyNetworkObject, Vector3 force, Vector3 point)\n        {",
                "private void PushRigidbodyRpc(NetworkObjectReference rigidbodyNetworkObject, Vector3 force, Vector3 point, RpcParams rpc = default)\n        {\n            // Horizen: only server simulation may apply native rigidbody forces.\n            if (!IsServer || rpc.Receive.SenderClientId != Unity.Netcode.NetworkManager.ServerClientId) return;");
            Replace(Path.Combine(staging, LookPath), "{ SerializeView(ref reader); });",
                "{\n                    // Horizen: remote clients do not drive native look state on the server.\n                    if (!IsSpawned || IsServer || sender != m_ServerID) return;\n                    if (reader.Length - reader.Position < 1 || reader.Length - reader.Position > 128) return;\n                    SerializeView(ref reader);\n                });");
        }

        private static void RequireBlob(string path, string expected)
        {
            var bytes = File.ReadAllBytes(path);
            var header = Encoding.ASCII.GetBytes("blob " + bytes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\0");
            var data = new byte[header.Length + bytes.Length];
            Buffer.BlockCopy(header, 0, data, 0, header.Length);
            Buffer.BlockCopy(bytes, 0, data, header.Length, bytes.Length);
            using var sha = SHA1.Create();
            var digest = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
            if (digest != expected) throw new InvalidOperationException("Vendor source revision mismatch: " + path + ". No package has been published. Review the changed source manually.");
        }

        private static void Replace(string path, string before, string after)
        {
            var bytes = File.ReadAllBytes(path);
            var bom = bytes.Length >= 3 && bytes[0] == 239 && bytes[1] == 187 && bytes[2] == 191;
            var source = File.ReadAllText(path).Replace("\r\n", "\n");
            var index = source.IndexOf(before, StringComparison.Ordinal);
            if (index < 0 || source.IndexOf(before, index + before.Length, StringComparison.Ordinal) >= 0)
                throw new InvalidOperationException("Vendor patch anchor must match exactly once: " + path);
            File.WriteAllText(path, source.Replace(before, after), new UTF8Encoding(bom));
        }
    }
}
