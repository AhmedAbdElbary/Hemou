using Hemou.Domain.Knowledge;

namespace Hemou.Application.Knowledge;

public sealed record IngestionSourceDescriptor(
    string Name,
    KnowledgeSourceKind Kind,
    string RootPath,
    string IndexProfile,
    IReadOnlyCollection<string> AllowedPrincipals);
