using System.Text.RegularExpressions;

namespace Hemou.Domain.Knowledge;

public sealed partial record BlobHash
{
    private BlobHash(string value) => Value = value;

    public string Value { get; }

    public static BlobHash Parse(string value)
    {
        if (!TryParse(value, out var hash))
            throw new ArgumentException("BlobHash must be 64 lowercase hexadecimal characters.", nameof(value));

        return hash!;
    }

    public static bool TryParse(string? value, out BlobHash? hash)
    {
        if (value is not null && Sha256HexRegex().IsMatch(value))
        {
            hash = new BlobHash(value);
            return true;
        }

        hash = null;
        return false;
    }

    public override string ToString() => Value;

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Sha256HexRegex();
}
