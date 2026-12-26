using System.Text.RegularExpressions;
using Hemou.Application.SoftwareKnowledge;

namespace Hemou.Infrastructure.SoftwareKnowledge.Contracts;

/// <summary>
/// Resolves contract <c>$ref</c> targets and <c>.proto</c> imports exclusively from an immutable in-memory
/// <see cref="ContractSnapshotBundle"/>. It never touches the filesystem or the network: absolute paths, URI
/// schemes, UNC/network paths, traversal outside the bundle root, symbolic-link entries and control characters
/// are rejected, and file-count, byte, expansion, depth and time caps are enforced for each parse.
/// </summary>
public sealed partial class ImmutableSnapshotRefResolver : IDisposable
{
    private readonly ContractSnapshotBundle _bundle;
    private readonly ApiContractParsingOptions _options;
    private readonly CancellationToken _callerToken;
    private readonly CancellationTokenSource _timeoutSource;
    private readonly Dictionary<string, ContractSnapshotFile> _loaded = new(StringComparer.Ordinal);
    private string? _mainPath;
    private long _totalBytes;
    private long _expandedNodes;

    public ImmutableSnapshotRefResolver(
        ContractSnapshotBundle bundle,
        ApiContractParsingOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(options);
        _bundle = bundle;
        _options = options;
        _callerToken = cancellationToken;
        _timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // A non-positive budget is already elapsed; cancel synchronously instead of racing a 0 ms timer.
        if (options.ParseTimeoutSeconds <= 0)
            _timeoutSource.Cancel();
        else
            _timeoutSource.CancelAfter(TimeSpan.FromSeconds(options.ParseTimeoutSeconds));
    }

    public ApiContractParsingOptions Options => _options;

    /// <summary>Cancelled when the caller cancels or <see cref="ApiContractParsingOptions.ParseTimeoutSeconds"/> elapses.</summary>
    public CancellationToken Token => _timeoutSource.Token;

    public IReadOnlyList<ResolvedContractFile> ResolvedFiles =>
        _loaded.Values
            .OrderBy(f => f.RelativePath, StringComparer.Ordinal)
            .Select(f => new ResolvedContractFile(f.RelativePath, f.FileHash))
            .ToArray();

    public ContractSnapshotFile LoadMain(string relativePath)
    {
        if (_mainPath is not null)
            throw new InvalidOperationException("The main contract file has already been loaded.");

        _mainPath = ResolvePath(string.Empty, relativePath);
        return Load(_mainPath);
    }

    /// <summary>
    /// Validates <paramref name="reference"/> (the file part of a <c>$ref</c> or an import path) and returns the
    /// normalized bundle path, resolved relative to the directory of <paramref name="baseFilePath"/>.
    /// </summary>
    public string ResolvePath(string baseFilePath, string reference)
    {
        ThrowIfTimedOut();
        ArgumentNullException.ThrowIfNull(baseFilePath);

        if (string.IsNullOrEmpty(reference))
            throw new ContractResolutionException(ContractResolutionFailure.NotFound, "Reference path is empty.");

        ValidateReferenceSyntax(reference);
        var decoded = Uri.UnescapeDataString(reference);
        if (!string.Equals(decoded, reference, StringComparison.Ordinal))
            ValidateReferenceSyntax(decoded);

        var segments = new List<string>();
        var baseSlash = baseFilePath.Replace('\\', '/').LastIndexOf('/');
        if (baseSlash > 0)
            segments.AddRange(baseFilePath[..baseSlash].Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries));

        foreach (var segment in decoded.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
                continue;

            if (segment == "..")
            {
                if (segments.Count == 0)
                {
                    throw new ContractResolutionException(
                        ContractResolutionFailure.PathTraversal,
                        $"Reference '{reference}' escapes the snapshot bundle root.");
                }

                segments.RemoveAt(segments.Count - 1);
                continue;
            }

            segments.Add(segment);
        }

        if (segments.Count == 0)
            throw new ContractResolutionException(ContractResolutionFailure.NotFound, $"Reference '{reference}' has no file name.");

        var normalized = string.Join('/', segments);
        EnsureNoSymbolicLinkPrefix(normalized);
        return normalized;
    }

    /// <summary>Returns <c>true</c> when the normalized path exists in the bundle; symbolic-link entries are rejected.</summary>
    public bool Exists(string normalizedPath)
    {
        ThrowIfTimedOut();
        if (!_bundle.TryGetFile(normalizedPath, out var file))
            return false;

        if (file.IsSymbolicLink)
        {
            throw new ContractResolutionException(
                ContractResolutionFailure.SymbolicLink,
                $"Reference '{normalizedPath}' targets a symbolic link entry.");
        }

        return true;
    }

    /// <summary>Loads a normalized bundle path, enforcing file-size, file-count and total-byte caps.</summary>
    public ContractSnapshotFile Load(string normalizedPath)
    {
        ThrowIfTimedOut();
        if (_loaded.TryGetValue(normalizedPath, out var cached))
            return cached;

        if (!Exists(normalizedPath) || !_bundle.TryGetFile(normalizedPath, out var file))
        {
            throw new ContractResolutionException(
                ContractResolutionFailure.NotFound,
                $"Referenced file '{normalizedPath}' is not part of the committed snapshot.");
        }

        if (file.Content.Length > _options.MaxSpecFileBytes)
        {
            throw new ContractResolutionException(
                ContractResolutionFailure.FileTooLarge,
                $"File '{normalizedPath}' exceeds MaxSpecFileBytes ({_options.MaxSpecFileBytes}).");
        }

        var referencedCount = _loaded.Keys.Count(k => !string.Equals(k, _mainPath, StringComparison.Ordinal));
        if (!string.Equals(normalizedPath, _mainPath, StringComparison.Ordinal) && referencedCount >= _options.MaxReferencedFiles)
        {
            throw new ContractResolutionException(
                ContractResolutionFailure.TooManyFiles,
                $"Contract references more than MaxReferencedFiles ({_options.MaxReferencedFiles}) files.");
        }

        if (_totalBytes + file.Content.Length > _options.MaxTotalReferencedBytes)
        {
            throw new ContractResolutionException(
                ContractResolutionFailure.TotalBytesExceeded,
                $"Contract exceeds MaxTotalReferencedBytes ({_options.MaxTotalReferencedBytes}).");
        }

        _totalBytes += file.Content.Length;
        _loaded[normalizedPath] = file;
        return file;
    }

    public void CountExpandedNodes(long count)
    {
        ThrowIfTimedOut();
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        _expandedNodes = count > _options.MaxExpandedNodes - _expandedNodes
            ? (long)_options.MaxExpandedNodes + 1
            : _expandedNodes + count;
        if (_expandedNodes > _options.MaxExpandedNodes)
        {
            throw new ContractResolutionException(
                ContractResolutionFailure.ExpandedNodesExceeded,
                $"Reference expansion exceeds MaxExpandedNodes ({_options.MaxExpandedNodes}).");
        }
    }

    public void EnsureDepth(int depth)
    {
        if (depth > _options.MaxSchemaDepth)
        {
            throw new ContractResolutionException(
                ContractResolutionFailure.DepthExceeded,
                $"Reference nesting exceeds MaxSchemaDepth ({_options.MaxSchemaDepth}).");
        }
    }

    public void ThrowIfTimedOut()
    {
        _callerToken.ThrowIfCancellationRequested();
        if (_timeoutSource.IsCancellationRequested)
        {
            throw new ContractResolutionException(
                ContractResolutionFailure.Timeout,
                $"Contract parsing exceeded ParseTimeoutSeconds ({_options.ParseTimeoutSeconds}).");
        }
    }

    public void Dispose() => _timeoutSource.Dispose();

    private static void ValidateReferenceSyntax(string reference)
    {
        if (reference.Any(char.IsControl))
        {
            throw new ContractResolutionException(
                ContractResolutionFailure.InvalidCharacters,
                "Reference contains NUL or control characters.");
        }

        if (reference.StartsWith(@"\\", StringComparison.Ordinal) || reference.StartsWith("//", StringComparison.Ordinal)
            || reference.StartsWith(@"\/", StringComparison.Ordinal) || reference.StartsWith(@"/\", StringComparison.Ordinal))
        {
            throw new ContractResolutionException(
                ContractResolutionFailure.NetworkPath,
                $"Reference '{reference}' is a UNC/network path.");
        }

        if (DriveLetterRegex().IsMatch(reference) || reference[0] is '/' or '\\')
        {
            throw new ContractResolutionException(
                ContractResolutionFailure.AbsolutePath,
                $"Reference '{reference}' is an absolute path.");
        }

        if (UriSchemeRegex().IsMatch(reference))
        {
            throw new ContractResolutionException(
                ContractResolutionFailure.UriScheme,
                $"Reference '{reference}' uses a URI scheme; only snapshot-relative references are allowed.");
        }
    }

    [GeneratedRegex("^[a-zA-Z]:")]
    private static partial Regex DriveLetterRegex();

    [GeneratedRegex("^[a-zA-Z][a-zA-Z0-9+.-]*:")]
    private static partial Regex UriSchemeRegex();

    private void EnsureNoSymbolicLinkPrefix(string normalizedPath)
    {
        var slash = normalizedPath.IndexOf('/');
        while (slash > 0)
        {
            if (_bundle.TryGetFile(normalizedPath[..slash], out var parent) && parent.IsSymbolicLink)
            {
                throw new ContractResolutionException(
                    ContractResolutionFailure.SymbolicLink,
                    $"Reference '{normalizedPath}' traverses a symbolic link entry.");
            }

            slash = normalizedPath.IndexOf('/', slash + 1);
        }
    }
}
