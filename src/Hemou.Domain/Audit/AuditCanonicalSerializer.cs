using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Hemou.Domain.Audit;

public static class AuditCanonicalSerializer
{
    public const int CurrentChainVersion = 1;

    public static ChainHash ComputePayloadDigest(string redactedPayloadJson)
    {
        ArgumentNullException.ThrowIfNull(redactedPayloadJson);
        try
        {
            using var doc = JsonDocument.Parse(redactedPayloadJson);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                WriteCanonicalElement(writer, doc.RootElement);
            }
            return ChainHash.ComputeSha256(stream.GetBuffer().AsSpan(0, (int)stream.Length));
        }
        catch (JsonException)
        {
            return ChainHash.ComputeSha256(redactedPayloadJson);
        }
    }

    /// <summary>
    /// Computes the SHA-256 chain hash over all integrity-relevant audit entry fields.
    /// Null <paramref name="sourceEventId"/> is encoded as a single NUL byte (<c>"\0"</c>)
    /// so it is distinct from any 36-character UUID or empty string.
    /// </summary>
    public static ChainHash ComputeEntryHash(
        int chainVersion,
        long sequenceNumber,
        Guid id,
        DateTimeOffset occurredAtUtc,
        string actorPrincipal,
        string actionType,
        string correlationId,
        string resourceId,
        Guid? sourceEventId,
        ChainHash payloadDigest,
        ChainHash prevHash)
    {
        if (chainVersion != CurrentChainVersion)
            throw new NotSupportedException($"Unsupported audit chain version '{chainVersion}'.");

        var utcMicros = FormatUtcMicroseconds(occurredAtUtc);
        using var ms = new MemoryStream(512);
        WriteLengthPrefixed(ms, chainVersion.ToString(CultureInfo.InvariantCulture));
        WriteLengthPrefixed(ms, sequenceNumber.ToString(CultureInfo.InvariantCulture));
        WriteLengthPrefixed(ms, id.ToString("D"));
        WriteLengthPrefixed(ms, utcMicros);
        WriteLengthPrefixed(ms, actorPrincipal);
        WriteLengthPrefixed(ms, actionType);
        WriteLengthPrefixed(ms, correlationId);
        WriteLengthPrefixed(ms, resourceId);
        WriteLengthPrefixed(ms, sourceEventId?.ToString("D") ?? "\0");
        WriteLengthPrefixed(ms, payloadDigest.Value);
        WriteLengthPrefixed(ms, prevHash.Value);

        return ChainHash.ComputeSha256(ms.GetBuffer().AsSpan(0, (int)ms.Length));
    }

    public static string FormatUtcMicroseconds(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        var truncatedTicks = utc.Ticks - (utc.Ticks % 10);
        return new DateTimeOffset(truncatedTicks, TimeSpan.Zero)
            .ToString("yyyy-MM-ddTHH:mm:ss.ffffffZ", CultureInfo.InvariantCulture);
    }

    private static void WriteLengthPrefixed(Stream stream, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        Span<byte> lenBuf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBuf, bytes.Length);
        stream.Write(lenBuf);
        stream.Write(bytes);
    }

    private static void WriteCanonicalElement(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var prop in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(prop.Name);
                    WriteCanonicalElement(writer, prop.Value);
                }
                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                    WriteCanonicalElement(writer, item);
                writer.WriteEndArray();
                break;

            case JsonValueKind.String:
                writer.WriteStringValue(element.GetString());
                break;

            case JsonValueKind.Number:
                if (element.TryGetInt64(out var l))
                    writer.WriteNumberValue(l);
                else if (element.TryGetDecimal(out var dec))
                    writer.WriteNumberValue(decimal.Parse(dec.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));
                else
                    writer.WriteNumberValue(element.GetDouble());
                break;

            case JsonValueKind.True:
                writer.WriteBooleanValue(true);
                break;

            case JsonValueKind.False:
                writer.WriteBooleanValue(false);
                break;

            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                writer.WriteNullValue();
                break;
        }
    }
}
