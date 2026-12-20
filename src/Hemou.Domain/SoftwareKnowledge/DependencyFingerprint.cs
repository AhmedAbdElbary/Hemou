using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Hemou.Domain.SoftwareKnowledge;

/// <summary>
/// Stable SHA-256 over the main contract file and every resolved referenced file, ordered by path,
/// so a change in any referenced file triggers a re-index even when the main file is unchanged.
/// </summary>
public sealed partial record DependencyFingerprint
{
    private DependencyFingerprint(string value) => Value = value;

    public string Value { get; }

    public static DependencyFingerprint Compute(IEnumerable<KeyValuePair<string, string>> fileHashesByPath)
    {
        ArgumentNullException.ThrowIfNull(fileHashesByPath);

        var canonical = new StringBuilder();
        foreach (var (path, hash) in fileHashesByPath
                     .DistinctBy(p => p.Key, StringComparer.Ordinal)
                     .OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(hash))
                throw new ArgumentException("Dependency path and hash cannot be empty.", nameof(fileHashesByPath));

            canonical.Append(path).Append('\0').Append(hash.Trim().ToLowerInvariant()).Append('\n');
        }

        if (canonical.Length == 0)
            throw new ArgumentException("At least the main contract file is required.", nameof(fileHashesByPath));

        return new DependencyFingerprint(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString()))));
    }

    public static DependencyFingerprint Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("DependencyFingerprint cannot be empty.", nameof(value));

        var normalized = value.Trim().ToLowerInvariant();
        if (!Sha256Regex().IsMatch(normalized))
            throw new ArgumentException("DependencyFingerprint must be 64 lowercase hexadecimal characters.", nameof(value));

        return new DependencyFingerprint(normalized);
    }

    public override string ToString() => Value;

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Sha256Regex();
}