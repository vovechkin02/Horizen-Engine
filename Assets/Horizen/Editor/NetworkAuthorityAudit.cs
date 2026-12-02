using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GreedyVox.NetCode;
using UnityEditor;
using UnityEditor.PackageManager;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEngine;

namespace Horizen.Editor
{
    /// <summary>Inventories vendor server RPC and message ingress sites for explicit human authorization review.</summary>
    internal static class NetworkAuthorityAudit
    {
        private static readonly Regex Ingress = new Regex(@"\b(?:Rpc\s*\(\s*SendTo\.(?:Server|Authority)|ServerRpc\b|RegisterNamedMessageHandler\s*\(|RegisterUnnamedMessageHandler\s*\(|OnUnnamedMessage\s*\+=|ConnectionApprovalCallback\s*[+=])", RegexOptions.Compiled);

        [MenuItem("Horizen/Networking/Audit Vendor Authority Ingress")]
        private static void Audit()
        {
            var package = PackageInfo.FindForAssembly(typeof(NetCodeManager).Assembly);
            if (package == null || !Directory.Exists(package.resolvedPath)) throw new InvalidOperationException("Installed GreedyVox package source is unavailable.");
            var files = Directory.GetFiles(package.resolvedPath, "*.cs", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal).ToArray();
            var report = new List<string>
            {
                "Horizen vendor authority ingress inventory — NOT a security certification",
                "Package: " + package.name + " " + package.version,
                "Inspect every listed ingress for actual sender identity, current ownership, target visibility, rate limits and payload validation.",
                "The Lua admission and possession policy does not intercept these native vendor ingress paths.",
                "Every candidate is unreviewed by this scanner. A missing candidate does not establish safety."
            };
            var count = 0;
            foreach (var path in files)
            {
                var line = 0;
                foreach (var source in File.ReadLines(path))
                {
                    line++;
                    if (source.TrimStart().StartsWith("//", StringComparison.Ordinal) || !Ingress.IsMatch(source)) continue;
                    count++;
                    report.Add(path.Substring(package.resolvedPath.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + ":" + line + " — " + source.Trim());
                }
            }
            report.Add("Candidates: " + count);
            var directory = Path.Combine("Library", "Horizen");
            Directory.CreateDirectory(directory);
            var output = Path.Combine(directory, "VendorAuthorityIngress.txt");
            File.WriteAllLines(output, report);
            Debug.LogWarning("Vendor ingress inventory written to " + output + ". Review and harden the installed package before admitting untrusted players.");
        }
    }
}
