using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Hemou.Application.SoftwareKnowledge;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.SoftwareKnowledge.Git;

public sealed class GitRepositoryConnector(
    GitProcessRunner processRunner,
    IOptionsMonitor<CodeKnowledgeOptions> optionsMonitor,
    IConfiguration configuration,
    ILogger<GitRepositoryConnector> logger) : IGitSyncService
{
    private const string LfsPointerPrefix = "version https://git-lfs.github.com/spec/v1";

    public async Task<GitSyncResult> SyncRepositoryAsync(
        ConfiguredRepositorySpec repository,
        Guid repositoryId,
        string? lastSyncedCommitSha,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        if (repositoryId == Guid.Empty)
            throw new ArgumentException("Repository id is required.", nameof(repositoryId));

        var options = optionsMonitor.CurrentValue;
        var timeout = TimeSpan.FromSeconds(options.SyncTimeoutSeconds);
        var secret = ResolveSecret(repository.CredentialSecretName);

        var workspaceRoot = Path.GetFullPath(options.WorkspaceRoot);
        Directory.CreateDirectory(workspaceRoot);

        var isolationRoot = Path.Combine(workspaceRoot, ".git-isolation", Guid.NewGuid().ToString("N"));
        var isolatedHome = Path.Combine(isolationRoot, "home");
        var emptyHooksDir = Path.Combine(isolationRoot, "hooks");
        var emptyGlobalConfig = Path.Combine(isolationRoot, "gitconfig");
        Directory.CreateDirectory(isolatedHome);
        Directory.CreateDirectory(emptyHooksDir);
        await File.WriteAllTextAsync(emptyGlobalConfig, string.Empty, cancellationToken);

        try
        {
            var repoDir = Path.Combine(workspaceRoot, repositoryId.ToString("N") + ".git");
            var existingSize = Directory.Exists(repoDir) ? ComputeDirectoryBytes(repoDir) : 0L;
            var workspaceSize = ComputeDirectoryBytes(workspaceRoot);
            if (workspaceSize > options.MaxWorkspaceDiskBytes)
            {
                throw new InvalidOperationException(
                    $"Workspace disk quota exceeded ({workspaceSize} > {options.MaxWorkspaceDiskBytes} bytes).");
            }

            await CloneOrFetchBareAsync(
                repository,
                repoDir,
                options,
                isolatedHome,
                emptyHooksDir,
                emptyGlobalConfig,
                timeout,
                secret,
                cancellationToken);

            var postRepoSize = ComputeDirectoryBytes(repoDir);
            if (postRepoSize > options.MaxRepoBytes)
            {
                throw new InvalidOperationException(
                    $"Repository '{repository.Name}' exceeded MaxRepoBytes ({postRepoSize} > {options.MaxRepoBytes} bytes).");
            }

            var downloadedDelta = Math.Max(0, postRepoSize - existingSize);
            if (downloadedDelta > options.MaxDownloadBytes)
            {
                throw new InvalidOperationException(
                    $"Repository '{repository.Name}' download exceeded MaxDownloadBytes ({downloadedDelta} > {options.MaxDownloadBytes} bytes).");
            }

            var headResult = await RunGitCheckedAsync(
                ["rev-parse", $"refs/heads/{repository.Branch}"],
                repoDir,
                isolatedHome,
                emptyHooksDir,
                emptyGlobalConfig,
                options.AllowedProtocols,
                timeout,
                secret,
                cancellationToken);

            var headSha = headResult.StandardOutput.Trim().ToLowerInvariant();
            if (string.Equals(headSha, lastSyncedCommitSha, StringComparison.OrdinalIgnoreCase))
            {
                return new GitSyncResult(headSha, IsFirstSync: false, ChangedFiles: [], SkippedCount: 0);
            }

            var treeEntries = await ReadTreeEntriesAsync(
                repoDir,
                headSha,
                isolatedHome,
                emptyHooksDir,
                emptyGlobalConfig,
                options.AllowedProtocols,
                timeout,
                cancellationToken);

            var ignorePatterns = new List<string>(options.ExcludeGlobs);
            if (treeEntries.TryGetValue(".gitignore", out var gitignoreEntry) &&
                gitignoreEntry.Type == "blob" &&
                gitignoreEntry.Size > 0 &&
                gitignoreEntry.Size <= options.MaxFileSizeBytes)
            {
                var gitignoreBlobs = await processRunner.ReadBlobsBatchAsync(
                    repoDir,
                    [gitignoreEntry.ObjectId],
                    options.MaxObjectBytes,
                    isolatedHome,
                    emptyHooksDir,
                    emptyGlobalConfig,
                    options.AllowedProtocols,
                    timeout,
                    cancellationToken);

                if (gitignoreBlobs.TryGetValue(gitignoreEntry.ObjectId, out var gitignoreBytes))
                {
                    var gitignoreText = Encoding.UTF8.GetString(gitignoreBytes);
                    ignorePatterns.AddRange(gitignoreText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
                }
            }

            var ignoreMatcher = new GitIgnoreMatcher(ignorePatterns);
            var isFirstSync = string.IsNullOrWhiteSpace(lastSyncedCommitSha) ||
                !await CommitExistsAsync(
                    repoDir,
                    lastSyncedCommitSha,
                    isolatedHome,
                    emptyHooksDir,
                    emptyGlobalConfig,
                    options.AllowedProtocols,
                    timeout,
                    cancellationToken);

            var rawChanges = isFirstSync
                ? treeEntries.Keys.Select(p => (Path: p, Kind: GitSyncFileChangeKind.Added)).ToList()
                : await ReadDiffChangesAsync(
                    repoDir,
                    lastSyncedCommitSha!,
                    headSha,
                    isolatedHome,
                    emptyHooksDir,
                    emptyGlobalConfig,
                    options.AllowedProtocols,
                    timeout,
                    cancellationToken);

            var changedFiles = new List<GitSyncedFile>();
            var candidatesToRead = new List<(string Path, GitSyncFileChangeKind Kind, TreeEntry Entry)>();
            var skippedCount = 0;

            foreach (var (path, kind) in rawChanges)
            {
                if (kind == GitSyncFileChangeKind.Deleted)
                {
                    changedFiles.Add(new GitSyncedFile(path, GitSyncFileChangeKind.Deleted, null, null, 0, null));
                    continue;
                }

                if (!treeEntries.TryGetValue(path, out var entry))
                {
                    skippedCount++;
                    continue;
                }

                if (entry.Mode is "120000" or "160000" || entry.Type != "blob")
                {
                    skippedCount++;
                    continue;
                }

                if (ignoreMatcher.IsIgnored(path))
                {
                    skippedCount++;
                    continue;
                }

                if (entry.Size < 0 || entry.Size > options.MaxObjectBytes || entry.Size > options.MaxFileSizeBytes)
                {
                    skippedCount++;
                    continue;
                }

                if (candidatesToRead.Count >= options.MaxFileCount)
                {
                    skippedCount++;
                    continue;
                }

                candidatesToRead.Add((path, kind, entry));
            }

            var objectIds = candidatesToRead.Select(c => c.Entry.ObjectId).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var blobs = await processRunner.ReadBlobsBatchAsync(
                repoDir,
                objectIds,
                options.MaxObjectBytes,
                isolatedHome,
                emptyHooksDir,
                emptyGlobalConfig,
                options.AllowedProtocols,
                timeout,
                cancellationToken);

            foreach (var (path, kind, entry) in candidatesToRead)
            {
                if (!blobs.TryGetValue(entry.ObjectId, out var bytes))
                {
                    skippedCount++;
                    continue;
                }

                if (IsBinaryContent(bytes) || IsLfsPointer(bytes))
                {
                    skippedCount++;
                    continue;
                }

                var fileHash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                var lineCount = CountLines(bytes);
                var language = DetectLanguage(path);

                changedFiles.Add(new GitSyncedFile(path, kind, fileHash, language, lineCount, bytes));
            }

            return new GitSyncResult(headSha, isFirstSync, changedFiles, skippedCount);
        }
        finally
        {
            TryDeleteDirectory(isolationRoot);
        }
    }

    private string? ResolveSecret(string? secretName)
    {
        if (string.IsNullOrWhiteSpace(secretName))
            return null;

        return configuration[secretName]
            ?? configuration[$"Hemou:CodeKnowledge:Secrets:{secretName}"];
    }

    private async Task CloneOrFetchBareAsync(
        ConfiguredRepositorySpec repository,
        string repoDir,
        CodeKnowledgeOptions options,
        string isolatedHome,
        string emptyHooksDir,
        string emptyGlobalConfig,
        TimeSpan timeout,
        string? secret,
        CancellationToken cancellationToken)
    {
        var depth = options.DefaultCloneDepth.ToString(CultureInfo.InvariantCulture);
        var filterArg = $"--filter=blob:limit={options.MaxObjectBytes.ToString(CultureInfo.InvariantCulture)}";

        if (!Directory.Exists(repoDir))
        {
            var filteredClone = await processRunner.RunAsync(
                [
                    "clone", "--bare", "--no-recurse-submodules",
                    "--depth", depth,
                    filterArg,
                    "--branch", repository.Branch,
                    "--single-branch",
                    repository.RemoteUrl,
                    repoDir
                ],
                workingDirectory: null,
                isolatedHome,
                emptyHooksDir,
                emptyGlobalConfig,
                options.AllowedProtocols,
                timeout,
                secret,
                cancellationToken);

            if (filteredClone.ExitCode == 0)
                return;

            TryDeleteDirectory(repoDir);
            logger.LogDebug(
                "Partial clone with blob filter failed for {Repo}; falling back to bounded shallow clone. Error: {Error}",
                repository.Name,
                filteredClone.StandardError);

            await RunGitCheckedAsync(
                [
                    "clone", "--bare", "--no-recurse-submodules",
                    "--depth", depth,
                    "--branch", repository.Branch,
                    "--single-branch",
                    repository.RemoteUrl,
                    repoDir
                ],
                workingDirectory: null,
                isolatedHome,
                emptyHooksDir,
                emptyGlobalConfig,
                options.AllowedProtocols,
                timeout,
                secret,
                cancellationToken);
            return;
        }

        // Re-pin origin before every fetch so a cached bare repo can never pull from a stale/foreign remote.
        await RunGitCheckedAsync(
            ["config", "remote.origin.url", repository.RemoteUrl],
            repoDir,
            isolatedHome,
            emptyHooksDir,
            emptyGlobalConfig,
            options.AllowedProtocols,
            timeout,
            secret,
            cancellationToken);

        var filteredFetch = await processRunner.RunAsync(
            [
                "fetch", "--no-recurse-submodules", "--prune",
                "--depth", depth,
                filterArg,
                "origin",
                $"+refs/heads/{repository.Branch}:refs/heads/{repository.Branch}"
            ],
            repoDir,
            isolatedHome,
            emptyHooksDir,
            emptyGlobalConfig,
            options.AllowedProtocols,
            timeout,
            secret,
            cancellationToken);

        if (filteredFetch.ExitCode == 0)
            return;

        logger.LogDebug(
            "Partial fetch with blob filter failed for {Repo}; falling back to bounded shallow fetch. Error: {Error}",
            repository.Name,
            filteredFetch.StandardError);

        await RunGitCheckedAsync(
            [
                "fetch", "--no-recurse-submodules", "--prune",
                "--depth", depth,
                "origin",
                $"+refs/heads/{repository.Branch}:refs/heads/{repository.Branch}"
            ],
            repoDir,
            isolatedHome,
            emptyHooksDir,
            emptyGlobalConfig,
            options.AllowedProtocols,
            timeout,
            secret,
            cancellationToken);
    }

    private async Task<bool> CommitExistsAsync(
        string repoDir,
        string commitSha,
        string isolatedHome,
        string emptyHooksDir,
        string emptyGlobalConfig,
        string allowedProtocols,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var result = await processRunner.RunAsync(
            ["cat-file", "-e", $"{commitSha}^{{commit}}"],
            repoDir,
            isolatedHome,
            emptyHooksDir,
            emptyGlobalConfig,
            allowedProtocols,
            timeout,
            credentialSecret: null,
            cancellationToken);

        return result.ExitCode == 0;
    }

    private async Task<Dictionary<string, TreeEntry>> ReadTreeEntriesAsync(
        string repoDir,
        string commitSha,
        string isolatedHome,
        string emptyHooksDir,
        string emptyGlobalConfig,
        string allowedProtocols,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var result = await RunGitCheckedAsync(
            ["ls-tree", "-r", "-l", "-z", commitSha],
            repoDir,
            isolatedHome,
            emptyHooksDir,
            emptyGlobalConfig,
            allowedProtocols,
            timeout,
            credentialSecret: null,
            cancellationToken);

        var entries = new Dictionary<string, TreeEntry>(StringComparer.Ordinal);
        var records = result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        foreach (var record in records)
        {
            var tabIdx = record.IndexOf('\t');
            if (tabIdx <= 0)
                continue;

            var meta = record[..tabIdx].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (meta.Length < 4)
                continue;

            var path = record[(tabIdx + 1)..];
            var size = meta[3] == "-"
                ? -1L
                : long.TryParse(meta[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                    ? parsed
                    : -1L;

            entries[path] = new TreeEntry(meta[0], meta[1], meta[2], size);
        }

        return entries;
    }

    private async Task<List<(string Path, GitSyncFileChangeKind Kind)>> ReadDiffChangesAsync(
        string repoDir,
        string oldCommitSha,
        string newCommitSha,
        string isolatedHome,
        string emptyHooksDir,
        string emptyGlobalConfig,
        string allowedProtocols,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var result = await RunGitCheckedAsync(
            ["diff-tree", "-r", "--name-status", "--no-renames", "-z", oldCommitSha, newCommitSha],
            repoDir,
            isolatedHome,
            emptyHooksDir,
            emptyGlobalConfig,
            allowedProtocols,
            timeout,
            credentialSecret: null,
            cancellationToken);

        var changes = new List<(string Path, GitSyncFileChangeKind Kind)>();
        var tokens = result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i + 1 < tokens.Length; i += 2)
        {
            var status = tokens[i];
            var path = tokens[i + 1];
            var kind = status[0] switch
            {
                'A' => GitSyncFileChangeKind.Added,
                'D' => GitSyncFileChangeKind.Deleted,
                _ => GitSyncFileChangeKind.Modified
            };
            changes.Add((path, kind));
        }

        return changes;
    }

    private async Task<GitProcessResult> RunGitCheckedAsync(
        IReadOnlyList<string> args,
        string? workingDirectory,
        string isolatedHome,
        string emptyHooksDir,
        string emptyGlobalConfig,
        string allowedProtocols,
        TimeSpan timeout,
        string? credentialSecret,
        CancellationToken cancellationToken)
    {
        var result = await processRunner.RunAsync(
            args,
            workingDirectory,
            isolatedHome,
            emptyHooksDir,
            emptyGlobalConfig,
            allowedProtocols,
            timeout,
            credentialSecret,
            cancellationToken);

        if (result.ExitCode != 0)
        {
            var sanitizedError = CredentialRedactor.Redact(result.StandardError, credentialSecret);
            throw new InvalidOperationException($"Git command '{args[0]}' failed ({result.ExitCode}): {sanitizedError}");
        }

        return result;
    }


    private static long ComputeDirectoryBytes(string path)
    {
        if (!Directory.Exists(path))
            return 0;

        long total = 0;
        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            try
            {
                total += new FileInfo(file).Length;
            }
            catch (IOException)
            {
            }
        }
        return total;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    private static bool IsBinaryContent(byte[] bytes)
    {
        var inspectLen = Math.Min(bytes.Length, 8192);
        for (var i = 0; i < inspectLen; i++)
        {
            if (bytes[i] == 0)
                return true;
        }

        return false;
    }

    private static bool IsLfsPointer(byte[] bytes)
    {
        if (bytes.Length > 1024)
            return false;

        var text = Encoding.UTF8.GetString(bytes);
        return text.StartsWith(LfsPointerPrefix, StringComparison.Ordinal);
    }

    private static int CountLines(byte[] bytes)
    {
        if (bytes.Length == 0)
            return 0;

        var count = 1;
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == (byte)'\n' && i < bytes.Length - 1)
                count++;
        }

        return count;
    }

    private static string DetectLanguage(string path)
    {
        var fileName = Path.GetFileName(path);
        if (string.Equals(fileName, "Dockerfile", StringComparison.OrdinalIgnoreCase))
            return "dockerfile";

        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".cs" => "csharp",
            ".ts" or ".tsx" => "typescript",
            ".js" or ".jsx" or ".mjs" or ".cjs" => "javascript",
            ".py" => "python",
            ".go" => "go",
            ".sql" => "sql",
            ".csproj" or ".xml" => "xml",
            ".json" => "json",
            ".yaml" or ".yml" => "yaml",
            ".md" or ".markdown" => "markdown",
            _ => "text"
        };
    }
}
