using Hemou.Domain.SoftwareKnowledge;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.SoftwareKnowledge;

public sealed class CodeKnowledgeOptionsValidator : IValidateOptions<CodeKnowledgeOptions>
{
    public ValidateOptionsResult Validate(string? name, CodeKnowledgeOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.WorkspaceRoot))
            return ValidateOptionsResult.Fail($"{CodeKnowledgeOptions.SectionName}:WorkspaceRoot is required.");

        if (string.IsNullOrWhiteSpace(options.SnapshotRoot))
            return ValidateOptionsResult.Fail($"{CodeKnowledgeOptions.SectionName}:SnapshotRoot is required.");

        if (options.MaxRepoBytes <= 0 ||
            options.MaxObjectBytes <= 0 ||
            options.MaxDownloadBytes <= 0 ||
            options.MaxWorkspaceDiskBytes <= 0 ||
            options.MaxFileCount <= 0 ||
            options.MaxFileSizeBytes <= 0 ||
            options.SyncTimeoutSeconds <= 0 ||
            options.DefaultCloneDepth <= 0)
        {
            return ValidateOptionsResult.Fail($"{CodeKnowledgeOptions.SectionName} quotas and timeouts must be positive.");
        }

        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var repo in options.Repositories)
        {
            if (string.IsNullOrWhiteSpace(repo.Name))
                return ValidateOptionsResult.Fail("Configured repository Name cannot be empty.");

            if (!seenNames.Add(repo.Name.Trim()))
                return ValidateOptionsResult.Fail($"Duplicate configured repository Name '{repo.Name}'.");

            try
            {
                RemoteUrl.Parse(repo.RemoteUrl);
                BranchName.Parse(repo.Branch);
            }
            catch (ArgumentException ex)
            {
                return ValidateOptionsResult.Fail($"Invalid repository '{repo.Name}' configuration: {ex.Message}");
            }

            if (repo.AllowedPrincipals.Count == 0 || repo.AllowedPrincipals.All(string.IsNullOrWhiteSpace))
                return ValidateOptionsResult.Fail($"Repository '{repo.Name}' must specify at least one AllowedPrincipal.");
        }

        return ValidateOptionsResult.Success;
    }
}
