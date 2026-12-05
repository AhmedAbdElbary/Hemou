using System.IO.Compression;

namespace Hemou.ParseWorker;

internal static class OfficeZipBudgetGuard
{
    private const int DefaultMaxEntryCount = 20_000;

    public static (bool IsValid, string? ErrorMessage) ValidateExpandedBudget(
        Stream stream,
        long maxExpandedBytes)
    {
        if (stream.CanSeek)
            stream.Position = 0;

        try
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            long cumulativeBytes = 0;
            var entryCount = 0;
            var buffer = new byte[16_384];

            foreach (var entry in archive.Entries)
            {
                entryCount++;
                if (entryCount > DefaultMaxEntryCount)
                    return (false, $"Office archive exceeds maximum entry count ({DefaultMaxEntryCount}).");

                using var entryStream = entry.Open();
                int read;
                while ((read = entryStream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cumulativeBytes += read;
                    if (cumulativeBytes > maxExpandedBytes)
                        return (false, $"Office document exceeds maximum expanded byte budget ({maxExpandedBytes} bytes).");
                }
            }

            if (stream.CanSeek)
                stream.Position = 0;

            return (true, null);
        }
        catch (InvalidDataException)
        {
            return (false, "Invalid or corrupted Office ZIP container.");
        }
    }
}
