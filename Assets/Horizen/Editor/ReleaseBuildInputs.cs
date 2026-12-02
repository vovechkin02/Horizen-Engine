using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Horizen.Editor
{
    /// <summary>Records a deterministic digest of checked-in project input files, not the built binary.</summary>
    internal static class ReleaseBuildInputs
    {
        internal static string HashFile(string path)
        {
            using var stream = File.OpenRead(path);
            using var sha = SHA256.Create();
            return Hex(sha.ComputeHash(stream));
        }

        private static string Hex(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();

        private static IEnumerable<string> Files(string directory)
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Release input directory is a symbolic link or reparse point: " + directory);
            foreach (var file in Directory.EnumerateFiles(directory))
            {
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Release input file is a symbolic link or reparse point: " + file);
                yield return file;
            }
            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                if (Path.GetFileName(child) == ".git") continue;
                foreach (var file in Files(child)) yield return file;
            }
        }

        internal static string Capture(string project, bool includeSettings = true)
        {
            var rows = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var folder in includeSettings ? new[] { "Assets", "Packages", "ProjectSettings" } : new[] { "Assets", "Packages" })
            {
                foreach (var file in Files(Path.Combine(project, folder)))
                {
                    var relative = Path.GetRelativePath(project, file).Replace('\\', '/');
                    if (relative.IndexOfAny(new[] { '\r', '\n', '\t' }) >= 0)
                        throw new IOException("Unsupported control character in release input path.");
                    rows.Add(relative, HashFile(file));
                }
            }
            using var sha = SHA256.Create();
            // File names and digests are framed, ordinal sorted and invariant across file enumeration order.
            var text = new StringBuilder();
            foreach (var row in rows) text.Append(row.Key.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(row.Key).Append('\t').Append(row.Value).Append('\n');
            return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString())));
        }
    }
}
