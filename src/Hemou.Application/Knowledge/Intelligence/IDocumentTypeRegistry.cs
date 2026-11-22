using Hemou.Domain.Knowledge.Intelligence;

namespace Hemou.Application.Knowledge.Intelligence;

public interface IDocumentTypeRegistry
{
    double DefaultConfidenceThreshold { get; }

    IReadOnlyList<DocumentTypeDefinition> GetAllTypes();

    DocumentTypeDefinition? FindType(string name);

    IReadOnlyList<TitleBlockTemplate> GetTemplatesForType(string typeName);

    TitleBlockTemplate? FindTemplate(string templateId);
}
