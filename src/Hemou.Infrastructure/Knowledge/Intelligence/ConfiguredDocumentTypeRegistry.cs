using Hemou.Application.Knowledge.Intelligence;
using Hemou.Domain.Knowledge.Intelligence;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Intelligence;

public sealed class ConfiguredDocumentTypeRegistry : IDocumentTypeRegistry
{
    private readonly IReadOnlyList<DocumentTypeDefinition> _types;
    private readonly IReadOnlyDictionary<string, DocumentTypeDefinition> _typesByName;
    private readonly IReadOnlyDictionary<string, TitleBlockTemplate> _templatesById;

    public ConfiguredDocumentTypeRegistry(IOptions<DocumentTypeRegistryOptions> options)
    {
        var opts = options.Value;
        DefaultConfidenceThreshold = opts.ConfidenceThreshold;

        _templatesById = opts.TitleBlockTemplates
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

        _types = opts.Types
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

        _typesByName = _types.ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);
    }

    public double DefaultConfidenceThreshold { get; }

    public IReadOnlyList<DocumentTypeDefinition> GetAllTypes() => _types;

    public DocumentTypeDefinition? FindType(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        return _typesByName.GetValueOrDefault(name.Trim());
    }

    public IReadOnlyList<TitleBlockTemplate> GetTemplatesForType(string typeName)
    {
        var docType = FindType(typeName);
        if (docType is null)
            return [];

        return docType.TitleBlockTemplateRefs
            .Select(id => _templatesById.GetValueOrDefault(id))
            .Where(t => t is not null)
            .Cast<TitleBlockTemplate>()
            .ToArray();
    }

    public TitleBlockTemplate? FindTemplate(string templateId)
    {
        if (string.IsNullOrWhiteSpace(templateId))
            return null;

        return _templatesById.GetValueOrDefault(templateId.Trim());
    }
}
