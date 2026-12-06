using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Hemou.Application.Admin;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Parsing;
using Hemou.Infrastructure.Knowledge.Formats;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Parsing;

public sealed class IsolatedParseWorkerClient(
    IOptions<ParsingOptions> parsingOptions,
    IOptions<ArchiveOptions> archiveOptions,
    IOptions<FormatRegistryOptions> formatOptions,
    ILogger<IsolatedParseWorkerClient> logger,
    IAdminConfigurationSnapshotProvider? snapshotProvider = null,
    Func<Process, long, double, IDisposable?>? jobAssigner = null) : IChildDocumentExtractor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ParseWorkerResponse> ExtractAsync(
        Stream content,
        ParseRequest request,
        int depth = 0,
        CancellationToken cancellationToken = default,
        ArchiveLineageBudget? lineageBudget = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(request);

        return await RunWorkerAsync(content, request, depth, environmentOverrides: null, onStarted: null, cancellationToken, lineageBudget);
    }

    public async Task<ParseWorkerResponse> RunWorkerAsync(
        Stream content,
        ParseRequest request,
        int depth = 0,
        IReadOnlyDictionary<string, string>? environmentOverrides = null,
        Action<Process>? onStarted = null,
        CancellationToken cancellationToken = default,
        ArchiveLineageBudget? lineageBudget = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(request);

        var pOpts = parsingOptions.Value;
        var aOpts = archiveOptions.Value;
        var fOpts = formatOptions.Value;
        var liveSettings = snapshotProvider?.Current.Settings;
        var workerMemoryMb = liveSettings?.WorkerMemoryMb ?? pOpts.WorkerMemoryMb;
        var workerTimeoutSeconds = liveSettings?.WorkerTimeoutSeconds ?? pOpts.WorkerTimeoutSeconds;

        var jobTempDir = Path.Combine(Path.GetTempPath(), "hemou-parseworker", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(jobTempDir);

        try
        {
            var safeFileName = Path.GetFileName(request.FileName);
            if (string.IsNullOrWhiteSpace(safeFileName))
                safeFileName = "input.bin";

            var inputPath = Path.Combine(jobTempDir, safeFileName);
            var quotaBytes = pOpts.TempStorageQuotaMb * 1024L * 1024L;

            long written = 0;
            await using (var fs = File.Create(inputPath))
            {
                var buffer = new byte[81_920];
                int read;
                while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    written += read;
                    if (written > quotaBytes)
                        return new ParseWorkerResponse(
                            ParseOutcome.Failed($"Document exceeds temp storage quota ({pOpts.TempStorageQuotaMb} MB)."),
                            []);

                    await fs.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }
            }

            var workerDllPath = ResolveWorkerAssemblyPath(pOpts.WorkerExecutablePath);
            if (workerDllPath is null)
            {
                return new ParseWorkerResponse(
                    ParseOutcome.Failed("ParseWorker executable could not be located."),
                    []);
            }

            var memoryLimitBytes = workerMemoryMb * 1024L * 1024L;
            var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            var startInfo = new ProcessStartInfo
            {
                FileName = OperatingSystem.IsWindows() ? "dotnet" : "/bin/sh",
                Arguments = OperatingSystem.IsWindows()
                    ? $"\"{workerDllPath}\""
                    : BuildUnixUlimitArgs(workerDllPath, memoryLimitBytes, workerTimeoutSeconds, pOpts.TempStorageQuotaMb),
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardInputEncoding = utf8NoBom,
                StandardOutputEncoding = utf8NoBom,
                StandardErrorEncoding = utf8NoBom
            };

            startInfo.Environment["DOTNET_GCHeapHardLimit"] = memoryLimitBytes.ToString("X");
            if (environmentOverrides is not null)
            {
                foreach (var kv in environmentOverrides)
                    startInfo.Environment[kv.Key] = kv.Value;
            }

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                return new ParseWorkerResponse(
                    ParseOutcome.Failed("Failed to start isolated parse worker process."),
                    []);
            }

            IDisposable? jobObject = null;
            if (OperatingSystem.IsWindows() || jobAssigner is not null)
            {
                var assigner = jobAssigner ?? WindowsJobObject.TryCreateAndAssign;
                jobObject = assigner(process, memoryLimitBytes, pOpts.WorkerCpuLimit);
                if (jobObject is null)
                {
                    logger.LogError("Failed to apply OS job object resource limits to isolated parse worker; failing closed.");
                    TryKillProcessTree(process);
                    return new ParseWorkerResponse(
                        ParseOutcome.Failed("Failed to apply OS resource limits to isolated parse worker."),
                        []);
                }
            }

            using var _jobGuard = jobObject;
            onStarted?.Invoke(process);

            var workerRequest = new ParseWorkerRequest(
                request.FileName,
                request.Format,
                inputPath,
                new WorkerLimits(
                    pOpts.MaxTableRows,
                    pOpts.MaxSpreadsheetCells,
                    pOpts.MaxEmailAttachments,
                    pOpts.MaxExpandedOfficeBytes,
                    fOpts.MaxPages,
                    pOpts.HeaderFooterMinPages,
                    pOpts.HeaderFooterRepeatThreshold,
                    aOpts.MaxDepth,
                    aOpts.MaxEntryCount,
                    aOpts.MaxUncompressedBytes,
                    aOpts.MaxCompressionRatio,
                    jobTempDir,
                    pOpts.TempStorageQuotaMb),
                depth,
                lineageBudget?.CumulativeEntryCount ?? 0,
                lineageBudget?.CumulativeUncompressedBytes ?? 0);

            var requestJson = JsonSerializer.Serialize(workerRequest, JsonOptions);
            await process.StandardInput.WriteAsync(requestJson);
            process.StandardInput.Close();

            var stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(workerTimeoutSeconds));

            try
            {
                await WaitForExitWithMemoryGuardAsync(process, memoryLimitBytes, timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                TryKillProcessTree(process);
                return new ParseWorkerResponse(ParseOutcome.Failed("Isolated parse worker timed out."), []);
            }
            catch (OperationCanceledException)
            {
                TryKillProcessTree(process);
                throw;
            }
            catch (InvalidOperationException ex)
            {
                TryKillProcessTree(process);
                return new ParseWorkerResponse(ParseOutcome.Failed(ex.Message), []);
            }

            var stdout = await stdoutTask;
            var stderr = await stderrTask;

            if (process.ExitCode != 0 && string.IsNullOrWhiteSpace(stdout))
            {
                logger.LogWarning(
                    "ParseWorker exited with code {ExitCode} for {FileName}. Stderr: {Stderr}",
                    process.ExitCode,
                    request.FileName,
                    stderr);
                return new ParseWorkerResponse(
                    ParseOutcome.Failed($"Isolated parse worker terminated unexpectedly (exit code {process.ExitCode})."),
                    []);
            }

            if (string.IsNullOrWhiteSpace(stdout))
            {
                return new ParseWorkerResponse(
                    ParseOutcome.Failed("Isolated parse worker returned empty output."),
                    []);
            }

            var response = JsonSerializer.Deserialize<ParseWorkerResponse>(stdout, JsonOptions);
            if (response is null)
            {
                return new ParseWorkerResponse(
                    ParseOutcome.Failed("Isolated parse worker returned invalid response."),
                    []);
            }

            if (lineageBudget is not null && response.Outcome.Status == ParseStatus.Parsed)
            {
                lineageBudget.CumulativeEntryCount = Math.Max(lineageBudget.CumulativeEntryCount, response.TotalEntryCount);
                lineageBudget.CumulativeUncompressedBytes = Math.Max(lineageBudget.CumulativeUncompressedBytes, response.TotalUncompressedBytes);
            }

            return response;
        }
        finally
        {
            try
            {
                if (Directory.Exists(jobTempDir))
                    Directory.Delete(jobTempDir, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort cleanup of temp dir.
            }
            catch (UnauthorizedAccessException)
            {
                // Best-effort cleanup of temp dir.
            }
        }
    }

    private static async Task WaitForExitWithMemoryGuardAsync(
        Process process,
        long memoryLimitBytes,
        CancellationToken cancellationToken)
    {
        using var pollCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var exitTask = process.WaitForExitAsync(pollCts.Token);

        while (!exitTask.IsCompleted)
        {
            try
            {
                process.Refresh();
                if (!process.HasExited && process.PrivateMemorySize64 > memoryLimitBytes)
                {
                    throw new InvalidOperationException(
                        $"Isolated parse worker exceeded memory limit ({memoryLimitBytes / (1024 * 1024)} MB).");
                }
            }
            catch (InvalidOperationException) when (process.HasExited)
            {
                break;
            }

            await Task.WhenAny(exitTask, Task.Delay(50, pollCts.Token));
        }

        await exitTask;
    }

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }
        catch (NotSupportedException)
        {
        }
    }

    private static string? ResolveWorkerAssemblyPath(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath))
            return configuredPath;

        var localCandidate = Path.Combine(AppContext.BaseDirectory, "Hemou.ParseWorker.dll");
        if (File.Exists(localCandidate))
            return localCandidate;

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var srcCandidate = Path.Combine(dir.FullName, "src", "Hemou.ParseWorker", "bin");
            if (Directory.Exists(srcCandidate))
            {
                var found = Directory.EnumerateFiles(srcCandidate, "Hemou.ParseWorker.dll", SearchOption.AllDirectories)
                    .FirstOrDefault();
                if (found is not null)
                    return found;
            }

            dir = dir.Parent;
        }

        return null;
    }

    private static string BuildUnixUlimitArgs(
        string workerDllPath,
        long memoryLimitBytes,
        int timeoutSeconds,
        int tempQuotaMb)
    {
        var memKb = Math.Max(65_536, memoryLimitBytes / 1024);
        var fileBlocks = Math.Max(1024, tempQuotaMb * 2048); // 512-byte blocks
        var escaped = workerDllPath.Replace("'", "'\\''");
        // RLIMIT_DATA (-d) caps committed writable memory; RLIMIT_AS (-v) breaks CoreCLR's up-front GC region reservation.
        // POSIX sh (dash) accepts only one resource flag per ulimit invocation.
        return $"-c \"ulimit -d {memKb} && ulimit -t {Math.Max(1, timeoutSeconds)} && ulimit -f {fileBlocks} && exec dotnet '{escaped}'\"";
    }
}
