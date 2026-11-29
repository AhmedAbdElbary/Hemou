using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Hemou.Infrastructure.SoftwareKnowledge.Git;

public sealed class GitProcessRunner(ILogger<GitProcessRunner> logger)
{
    public async Task<GitProcessResult> RunAsync(
        IReadOnlyList<string> gitArgs,
        string? workingDirectory,
        string isolatedHomeDir,
        string emptyHooksDir,
        string emptyGlobalConfigPath,
        string allowedProtocols,
        TimeSpan timeout,
        string? credentialSecret,
        CancellationToken cancellationToken)
    {
        using var process = CreateProcess(
            gitArgs,
            workingDirectory,
            isolatedHomeDir,
            emptyHooksDir,
            emptyGlobalConfigPath,
            allowedProtocols,
            credentialSecret,
            redirectStandardInput: false);

        if (!process.Start())
            throw new InvalidOperationException("Failed to start git process.");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        try
        {
            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

            await process.WaitForExitAsync(timeoutCts.Token);

            var stdout = await stdoutTask;
            var stderr = CredentialRedactor.Redact(await stderrTask, credentialSecret);

            if (!string.IsNullOrWhiteSpace(stderr))
                logger.LogDebug("git stderr: {Stderr}", stderr);

            return new GitProcessResult(process.ExitCode, stdout, stderr);
        }
        catch (OperationCanceledException)
        {
            TryKillProcessTree(process);
            throw;
        }
    }

    public async Task<Dictionary<string, byte[]>> ReadBlobsBatchAsync(
        string workingDirectory,
        IReadOnlyList<string> objectIds,
        long maxObjectBytes,
        string isolatedHomeDir,
        string emptyHooksDir,
        string emptyGlobalConfigPath,
        string allowedProtocols,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var results = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        if (objectIds.Count == 0)
            return results;

        using var process = CreateProcess(
            ["cat-file", "--batch"],
            workingDirectory,
            isolatedHomeDir,
            emptyHooksDir,
            emptyGlobalConfigPath,
            allowedProtocols,
            credentialSecret: null,
            redirectStandardInput: true);

        if (!process.Start())
            throw new InvalidOperationException("Failed to start git cat-file --batch process.");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        try
        {
            var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

            await using (var stdin = process.StandardInput)
            {
                foreach (var oid in objectIds)
                    await stdin.WriteLineAsync(oid.AsMemory(), timeoutCts.Token);
            }

            var stream = process.StandardOutput.BaseStream;
            foreach (var _ in objectIds)
            {
                var headerLine = await ReadAsciiLineAsync(stream, timeoutCts.Token);
                if (headerLine is null)
                    break;

                var parts = headerLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && string.Equals(parts[1], "missing", StringComparison.Ordinal))
                    continue;

                if (parts.Length < 3 || !long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var size))
                    throw new InvalidOperationException($"Unexpected git cat-file header: '{headerLine}'.");

                var oid = parts[0];
                if (size > maxObjectBytes)
                {
                    await SkipBytesAsync(stream, size + 1, timeoutCts.Token);
                    continue;
                }

                var buffer = new byte[size];
                await ReadExactAsync(stream, buffer, timeoutCts.Token);
                // Consume trailing LF after object payload
                await SkipBytesAsync(stream, 1, timeoutCts.Token);

                results[oid] = buffer;
            }

            await process.WaitForExitAsync(timeoutCts.Token);
            var stderr = CredentialRedactor.Redact(await stderrTask, null);
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"git cat-file --batch failed ({process.ExitCode}): {stderr}");

            return results;
        }
        catch (OperationCanceledException)
        {
            TryKillProcessTree(process);
            throw;
        }
    }

    private static Process CreateProcess(
        IReadOnlyList<string> gitArgs,
        string? workingDirectory,
        string isolatedHomeDir,
        string emptyHooksDir,
        string emptyGlobalConfigPath,
        string allowedProtocols,
        string? credentialSecret,
        bool redirectStandardInput)
    {
        var psi = new ProcessStartInfo("git")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = redirectStandardInput,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            psi.WorkingDirectory = workingDirectory;
            psi.ArgumentList.Add("--git-dir");
            psi.ArgumentList.Add(workingDirectory);
        }

        // Hardened environment: isolate from host/user git config, prompts, credential helpers, and LFS smudge.
        psi.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        psi.Environment["GIT_CONFIG_GLOBAL"] = emptyGlobalConfigPath;
        psi.Environment["HOME"] = isolatedHomeDir;
        psi.Environment["USERPROFILE"] = isolatedHomeDir;
        psi.Environment["XDG_CONFIG_HOME"] = isolatedHomeDir;
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GIT_ASKPASS"] = string.Empty;
        psi.Environment["SSH_ASKPASS"] = string.Empty;
        psi.Environment["GIT_LFS_SKIP_SMUDGE"] = "1";
        psi.Environment["GIT_ALLOW_PROTOCOL"] = allowedProtocols;

        if (!string.IsNullOrEmpty(credentialSecret))
        {
            psi.Environment["GIT_CONFIG_COUNT"] = "1";
            psi.Environment["GIT_CONFIG_KEY_0"] = "http.extraHeader";
            psi.Environment["GIT_CONFIG_VALUE_0"] = $"Authorization: Bearer {credentialSecret}";
        }

        // Hardened per-invocation config flags.
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add($"core.hooksPath={emptyHooksDir}");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("credential.helper=");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("core.fsmonitor=false");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("protocol.ext.allow=never");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("submodule.recurse=false");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("filter.lfs.process=");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("filter.lfs.smudge=");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("filter.lfs.clean=");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("core.symlinks=false");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("uploadpack.allowFilter=true");

        foreach (var arg in gitArgs)
            psi.ArgumentList.Add(arg);

        return new Process { StartInfo = psi };
    }

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Best-effort cleanup on timeout/cancellation.
        }
    }

    private static async Task<string?> ReadAsciiLineAsync(Stream stream, CancellationToken cancellationToken)
    {
        var bytes = new List<byte>(64);
        var buf = new byte[1];
        while (true)
        {
            var read = await stream.ReadAsync(buf.AsMemory(0, 1), cancellationToken);
            if (read == 0)
                return bytes.Count == 0 ? null : Encoding.UTF8.GetString(bytes.ToArray());

            if (buf[0] == (byte)'\n')
                return Encoding.UTF8.GetString(bytes.ToArray());

            if (buf[0] != (byte)'\r')
                bytes.Add(buf[0]);
        }
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), cancellationToken);
            if (read == 0)
                throw new EndOfStreamException("Unexpected end of stream reading git object.");
            offset += read;
        }
    }

    private static async Task SkipBytesAsync(Stream stream, long count, CancellationToken cancellationToken)
    {
        var remaining = count;
        var scratch = new byte[Math.Min(8192, (int)Math.Max(1, count))];
        while (remaining > 0)
        {
            var toRead = (int)Math.Min(scratch.Length, remaining);
            var read = await stream.ReadAsync(scratch.AsMemory(0, toRead), cancellationToken);
            if (read == 0)
                break;
            remaining -= read;
        }
    }
}
