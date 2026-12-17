namespace Hemou.Application.Knowledge.Parsing;

public sealed record WorkerLimits(
    int MaxTableRows,
    int MaxSpreadsheetCells,
    int MaxEmailAttachments,
    long MaxExpandedOfficeBytes,
    int MaxPages,
    int HeaderFooterMinPages,
    double HeaderFooterRepeatThreshold,
    int ArchiveMaxDepth,
    int ArchiveMaxEntryCount,
    long ArchiveMaxUncompressedBytes,
    double ArchiveMaxCompressionRatio,
    string TempDir,
    int TempStorageQuotaMb);
