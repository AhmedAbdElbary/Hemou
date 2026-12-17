using Hemou.Application.Admin;
using Hemou.Application.Knowledge.Intelligence;
using Hemou.Domain.Knowledge.Intelligence;
using Hemou.Infrastructure.Knowledge.Extraction;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Intelligence;

public sealed class ConfiguredDocumentTypeRegistry : IDocumentTypeRegistry
{
    private readonly IReadOnlyList<DocumentTypeDefinition> _baselineTypes;
    private readonly IReadOnlyDictionary<string, DocumentTypeDefinition> _baselineTypesByName;
    private readonly IReadOnlyDictionary<string, TitleBlockTemplate> _baselineTemplatesById;
    private readonly IAdminConfigurationSnapshotProvider? _snapshotProvider;
    private readonly object _sync = new();

    private long _cachedSnapshotVersion = -1;
    private IReadOnlyList<DocumentTypeDefinition> _cachedTypes = [];
    private IReadOnlyDictionary<string, DocumentTypeDefinition> _cachedTypesByName = new Dictionary<string, DocumentTypeDefinition>(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, TitleBlockTemplate> _cachedTemplatesById = new Dictionary<string, TitleBlockTemplate>(StringComparer.OrdinalIgnoreCase);

    public ConfiguredDocumentTypeRegistry(
        IOptions<DocumentTypeRegistryOptions> options,
        IAdminConfigurationSnapshotProvider? snapshotProvider = null)
    {
        _snapshotProvider = snapshotProvider;
        var opts = options.Value;
        DefaultConfidenceThreshold = opts.ConfidenceThreshold;

        _baselineTemplatesById = opts.TitleBlockTemplates
            .Select(t => new TitleBlockTemplate(
                t.Id.Trim(),
                t.SignatureRules.ToArray(),
                t.Zones.Select(z => new TitleBlockZone(
                    z.FieldName.Trim(),
                    z.NormalizedLeft,
                    z.NormalizedBottom,
                    z.NormalizedRight,
                    z.NormalizedTop)).ToArray()))
            .ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);

        _baselineTypes = opts.Types
            .Select(t => new DocumentTypeDefinition(
                t.Name.Trim(),
                t.ClassifierRules.Select(r => new ClassifierRule(r.Kind.Trim(), r.Pattern, r.Weight)).ToArray(),
                t.FieldSchemas.Select(f => new FieldSchemaDefinition(
                    f.Name.Trim(),
                    f.DataType,
                    f.Required,
                    string.IsNullOrWhiteSpace(f.ValidatorKey) ? null : f.ValidatorKey.Trim(),
                    string.IsNullOrWhiteSpace(f.NormalizerKey) ? null : f.NormalizerKey.Trim(),
                    f.IsPersonalData)).ToArray(),
                t.TitleBlockTemplateRefs.Select(r => r.Trim()).ToArray(),
                string.IsNullOrWhiteSpace(t.ChunkingStrategy) ? "Generic" : t.ChunkingStrategy.Trim(),
                string.IsNullOrWhiteSpace(t.DisplayLabel) ? t.Name.Trim() : t.DisplayLabel.Trim(),
                t.ConfidenceThreshold))
            .ToArray();

        _baselineTypesByName = _baselineTypes.ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);
        _cachedTypes = _baselineTypes;
        _cachedTypesByName = _baselineTypesByName;
        _cachedTemplatesById = _baselineTemplatesById;
    }

    public double DefaultConfidenceThreshold { get; }

    public IReadOnlyList<DocumentTypeDefinition> GetAllTypes()
    {
        EnsureCurrentSnapshot();
        return _cachedTypes;
    }

    public DocumentTypeDefinition? FindType(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        EnsureCurrentSnapshot();
        return _cachedTypesByName.GetValueOrDefault(name.Trim());
    }

    public IReadOnlyList<TitleBlockTemplate> GetTemplatesForType(string typeName)
    {
        var docType = FindType(typeName);
        if (docType is null)
            return [];

        EnsureCurrentSnapshot();
        return docType.TitleBlockTemplateRefs
            .Select(id => _cachedTemplatesById.GetValueOrDefault(id))
            .Where(t => t is not null)
            .Cast<TitleBlockTemplate>()
            .ToArray();
    }

    public TitleBlockTemplate? FindTemplate(string templateId)
    {
        if (string.IsNullOrWhiteSpace(templateId))
            return null;

        EnsureCurrentSnapshot();
        return _cachedTemplatesById.GetValueOrDefault(templateId.Trim());
    }

    private void EnsureCurrentSnapshot()
    {
        if (_snapshotProvider is null)
            return;

        var snap = _snapshotProvider.Current;
        if (snap.Version == _cachedSnapshotVersion || (snap.DocumentTypes.Count == 0 && snap.Templates.Count == 0))
            return;

        lock (_sync)
        {
            if (snap.Version == _cachedSnapshotVersion)
                return;

            var templates = new Dictionary<string, TitleBlockTemplate>(_baselineTemplatesById, StringComparer.OrdinalIgnoreCase);
            foreach (var t in snap.Templates)
            {
                templates[t.Id] = new TitleBlockTemplate(
                    t.Id,
                    t.SignatureRules.ToArray(),
                    t.Zones.Select(z => new TitleBlockZone(z.FieldName, z.NormalizedLeft, z.NormalizedBottom, z.NormalizedRight, z.NormalizedTop)).ToArray());
            }

            var types = new Dictionary<string, DocumentTypeDefinition>(_baselineTypesByName, StringComparer.OrdinalIgnoreCase);
            foreach (var d in snap.DocumentTypes)
            {
                _baselineTypesByName.TryGetValue(d.Name, out var baseline);
                var rules = d.ClassifierRules.Select(r =>
                {
                    var kind = baseline?.ClassifierRules.FirstOrDefault(br => string.Equals(br.Pattern, r.Pattern, StringComparison.Ordinal))?.Kind
                               ?? (r.Pattern.StartsWith('.') ? "Extension" : "TextContains");
                    return new ClassifierRule(kind, r.Pattern, r.Weight);
                }).ToArray();

                var baselineFieldsByName = baseline?.FieldSchemas
                    .ToDictionary(bf => bf.Name, StringComparer.OrdinalIgnoreCase);

                var fields = d.Fields.Select(f =>
                {
                    FieldSchemaDefinition? baselineField = null;
                    baselineFieldsByName?.TryGetValue(f.Name, out baselineField);

                    var isLegacyValidatorKeyInRegex =
                        string.IsNullOrWhiteSpace(f.ValidatorKey) &&
                        !string.IsNullOrEmpty(f.ValidationRegex) &&
                        string.Equals(f.ValidationRegex, f.ValidationRegex.Trim(), StringComparison.Ordinal) &&
                        FieldValidatorRegistry.IsKnownValidatorKey(f.ValidationRegex);

                    var validatorKey = !string.IsNullOrWhiteSpace(f.ValidatorKey)
                        ? f.ValidatorKey.Trim()
                        : isLegacyValidatorKeyInRegex
                            ? f.ValidationRegex!.Trim()
                            : baselineField?.ValidatorKey;

                    var normalizerKey = !string.IsNullOrWhiteSpace(f.NormalizerKey)
                        ? f.NormalizerKey.Trim()
                        : baselineField?.NormalizerKey;

                    var validationRegex = isLegacyValidatorKeyInRegex
                        ? null
                        : string.IsNullOrWhiteSpace(f.ValidationRegex)
                            ? baselineField?.ValidationRegex
                            : f.ValidationRegex;

                    return new FieldSchemaDefinition(
                        f.Name,
                        Enum.TryParse<FieldDataType>(f.DataType, true, out var dt) ? dt : FieldDataType.String,
                        f.Required,
                        validatorKey,
                        normalizerKey,
                        f.IsPersonalData,
                        validationRegex);
                }).ToArray();

                types[d.Name] = new DocumentTypeDefinition(
                    d.Name,
                    rules,
                    fields,
                    baseline?.TitleBlockTemplateRefs ?? [],
                    baseline?.ChunkingStrategy ?? "Generic",
                    string.IsNullOrWhiteSpace(d.Description) ? d.Name : d.Description,
                    baseline?.ConfidenceThreshold);
            }

            _cachedTemplatesById = templates;
            _cachedTypesByName = types;
            _cachedTypes = types.Values.ToArray();
            _cachedSnapshotVersion = snap.Version;
        }
    }
}
