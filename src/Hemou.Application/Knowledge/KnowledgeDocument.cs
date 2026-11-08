using Hemou.Domain.Knowledge;

namespace Hemou.Application.Knowledge;

public sealed record KnowledgeDocument(
    string ExternalId,
    string SourceUri,
    string Title,
    KnowledgeSourceKind SourceKind,
    string IndexProfileName,
    string ContentHash,
    IReadOnlyCollection<string> AllowedPrincipals, // RBAC/ACL tags (groups, roles, tenant)
    IReadOnlyDictionary<string, string> Attributes, // Extensible: repo, commit_sha, service_name
    string RawContent);
