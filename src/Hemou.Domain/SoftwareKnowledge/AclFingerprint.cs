using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Hemou.SharedKernel;

namespace Hemou.Domain.SoftwareKnowledge;

public sealed partial record AclFingerprint
{
    private AclFingerprint(string value) => Value = value;

    public string Value { get; }

    public static AclFingerprint FromAcl(AccessControlList acl)
    {
        ArgumentNullException.ThrowIfNull(acl);

        var sortedPrincipals = acl.AllowedPrincipals
            .Select(p => p.ToString())
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();

        var canonical = string.Join('\n', sortedPrincipals);
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return new AclFingerprint(Convert.ToHexStringLower(hashBytes));
    }

    public static AclFingerprint Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("AclFingerprint cannot be empty.", nameof(value));

        var normalized = value.Trim().ToLowerInvariant();
        if (!Sha256Regex().IsMatch(normalized))
            throw new ArgumentException("AclFingerprint must be 64 lowercase hexadecimal characters.", nameof(value));

        return new AclFingerprint(normalized);
    }

    public override string ToString() => Value;

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Sha256Regex();
}
