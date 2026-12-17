using Hemou.Application.Admin;
using Hemou.Application.Knowledge.Formats;
using Hemou.Domain.Knowledge.Formats;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Formats;

public sealed class ConfiguredFormatRegistry(
    IOptions<FormatRegistryOptions> options,
    IAdminConfigurationSnapshotProvider? snapshotProvider = null) : IFormatRegistry
{
    public FormatDecision Resolve(string extension, string detectedMimeType, long byteSize)
    {
        var opts = options.Value;
        var normalizedExt = NormalizeExtension(extension);
        var normalizedMime = detectedMimeType.Trim().ToLowerInvariant();

        if (opts.DeniedExtensions.Any(e => string.Equals(NormalizeExtension(e), normalizedExt, StringComparison.Ordinal)) ||
            opts.DeniedMimeTypes.Any(m => string.Equals(m.Trim(), normalizedMime, StringComparison.OrdinalIgnoreCase)))
        {
            return FormatDecision.Unsupported(UnsupportedReason.Denied);
        }

        var effectiveRules = GetEffectiveRules(opts.Rules);
        var rule = FindMatchingRule(effectiveRules, normalizedExt, normalizedMime);
        if (rule is null)
            return FormatDecision.Unsupported(UnsupportedReason.Unknown);

        if (!rule.Enabled)
            return FormatDecision.Unsupported(UnsupportedReason.Disabled);

        var maxBytes = rule.MaxBytes ?? opts.DefaultMaxBytes;
        if (byteSize > maxBytes)
            return FormatDecision.Unsupported(UnsupportedReason.TooLarge);

        var definition = new FormatDefinition(
            rule.Name,
            rule.Extensions.Select(NormalizeExtension).ToArray(),
            rule.MimeTypes.Select(m => m.Trim().ToLowerInvariant()).ToArray(),
            rule.Enabled,
            rule.MaxBytes,
            rule.ParserName);

        return FormatDecision.Supported(definition);
    }

    private FormatRuleOptions[] GetEffectiveRules(FormatRuleOptions[] baseline)
    {
        var snapshotFormats = snapshotProvider?.Current.Formats;
        if (snapshotFormats is null || snapshotFormats.Count == 0)
            return baseline;

        return snapshotFormats.Select(f => new FormatRuleOptions
        {
            Name = f.Name,
            Extensions = f.Extensions.ToArray(),
            MimeTypes = f.MimeTypes.ToArray(),
            Enabled = f.Enabled,
            MaxBytes = f.MaxBytes,
            ParserName = f.ParserName
        }).ToArray();
    }

    private static FormatRuleOptions? FindMatchingRule(
        FormatRuleOptions[] rules,
        string normalizedExt,
        string normalizedMime)
    {
        var exactMatch = rules.FirstOrDefault(r =>
            r.Extensions.Any(e => string.Equals(NormalizeExtension(e), normalizedExt, StringComparison.Ordinal)) &&
            r.MimeTypes.Any(m => string.Equals(m.Trim(), normalizedMime, StringComparison.OrdinalIgnoreCase)));

        if (exactMatch is not null)
            return exactMatch;

        if (string.Equals(normalizedMime, "text/plain", StringComparison.Ordinal) ||
            string.Equals(normalizedMime, "application/zip", StringComparison.Ordinal))
        {
            return null;
        }

        return rules.FirstOrDefault(r =>
            r.MimeTypes.Any(m => string.Equals(m.Trim(), normalizedMime, StringComparison.OrdinalIgnoreCase)));
    }

    private static string NormalizeExtension(string extension)
    {
        var trimmed = extension.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(trimmed))
            return string.Empty;

        return trimmed.StartsWith('.') ? trimmed : $".{trimmed}";
    }
}
