using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace Jukebox.Launcher.Updates;

// Reads the SHA256SUMS file published next to each server release, in the
// format sha256sum writes: "<hex digest>  <file name>", with an optional
// "*" before the name for binary mode.
public static class ChecksumFile
{
    public const string AssetName = "SHA256SUMS";

    public static string ComputeSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);

        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    public static IReadOnlyDictionary<string, string> Parse(string contents)
    {
        ArgumentNullException.ThrowIfNull(contents);

        var digests = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawLine in contents.Split('\n'))
        {
            var line = rawLine.Trim();

            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var separator = line.IndexOfAny(new[] { ' ', '\t' });

            if (separator <= 0)
            {
                continue;
            }

            var digest = line[..separator].ToLowerInvariant();
            var name = line[separator..].TrimStart(' ', '\t').TrimStart('*');

            if (name.Length > 0)
            {
                digests[name] = digest;
            }
        }

        return digests;
    }
}
