using System.Text;
using System.Text.Json;

namespace Hemou.Application.Workflow;

internal static class JwtScopeReader
{
    public static HashSet<string> ExtractScopes(string bearerToken)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var parts = bearerToken.Split('.');
        if (parts.Length < 2)
            return result;

        try
        {
            var payloadJson = Encoding.UTF8.GetString(DecodeBase64Url(parts[1]));
            using var doc = JsonDocument.Parse(payloadJson);
            var root = doc.RootElement;

            AddScopesFromClaim(root, "scope", result);
            AddScopesFromClaim(root, "scp", result);
        }
        catch (FormatException)
        {
        }
        catch (JsonException)
        {
        }

        return result;
    }

    private static void AddScopesFromClaim(JsonElement root, string claimName, HashSet<string> target)
    {
        if (!root.TryGetProperty(claimName, out var el))
            return;

        if (el.ValueKind == JsonValueKind.String)
        {
            var raw = el.GetString();
            if (!string.IsNullOrWhiteSpace(raw))
            {
                foreach (var s in raw.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    target.Add(s);
            }
        }
        else if (el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                    target.Add(item.GetString()!.Trim());
            }
        }
    }

    private static byte[] DecodeBase64Url(string input)
    {
        var padded = input.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
        }

        return Convert.FromBase64String(padded);
    }
}
