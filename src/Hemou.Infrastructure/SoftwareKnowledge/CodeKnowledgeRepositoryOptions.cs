namespace Hemou.Infrastructure.SoftwareKnowledge;

public sealed class CodeKnowledgeRepositoryOptions
{
    public string Name { get; set; } = string.Empty;
    public string RemoteUrl { get; set; } = string.Empty;
    public string Branch { get; set; } = "main";
    public List<string> AllowedPrincipals { get; set; } = [];
    public string? CredentialSecretName { get; set; }
}
