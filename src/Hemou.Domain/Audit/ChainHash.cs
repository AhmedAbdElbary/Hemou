using System.Security.Cryptography;
using System.Text;

namespace Hemou.Domain.Audit;

public readonly record struct ChainHash
{
    public static readonly ChainHash Zero = new(new string('0', 64));

    public string Value { get; }

    public ChainHash(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length != 64 || !IsLowerHex(value))
            throw new ArgumentException("ChainHash must be a 64-character lowercase hexadecimal string.", nameof(value));

        Value = value;
    }

    public static ChainHash ComputeSha256(ReadOnlySpan<byte> data)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(data, hash);
        return new ChainHash(Convert.ToHexStringLower(hash));
    }

    public static ChainHash ComputeSha256(string utf8Text)
    {
        ArgumentNullException.ThrowIfNull(utf8Text);
        return ComputeSha256(Encoding.UTF8.GetBytes(utf8Text));
    }

    public override string ToString() => Value;

    private static bool IsLowerHex(string s)
    {
        foreach (var c in s)
        {
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                return false;
        }
        return true;
    }
}
