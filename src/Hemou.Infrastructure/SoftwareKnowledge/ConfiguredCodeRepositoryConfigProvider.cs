using Hemou.Application.SoftwareKnowledge;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.SoftwareKnowledge;

public sealed class ConfiguredCodeRepositoryConfigProvider(
    IOptionsMonitor<CodeKnowledgeOptions> optionsMonitor) : ICodeRepositoryConfigProvider
{
    public ConfiguredRepositorySpec? GetByName(string repositoryName)
    {
        if (string.IsNullOrWhiteSpace(repositoryName))
            return null;

        var repo = optionsMonitor.CurrentValue.Repositories
            .FirstOrDefault(r => string.Equals(r.Name.Trim(), repositoryName.Trim(), StringComparison.OrdinalIgnoreCase));

        return repo is null ? null : Map(repo);
    }

    public IReadOnlyList<ConfiguredRepositorySpec> GetAll() =>
        optionsMonitor.CurrentValue.Repositories.Select(Map).ToArray();

    private static ConfiguredRepositorySpec Map(CodeKnowledgeRepositoryOptions repo) =>
        new(
            repo.Name.Trim(),
            repo.RemoteUrl.Trim(),
            repo.Branch.Trim(),
            repo.AllowedPrincipals.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).ToArray(),
            string.IsNullOrWhiteSpace(repo.CredentialSecretName) ? null : repo.CredentialSecretName.Trim());
}
