using Hemou.Domain.Knowledge;

namespace Hemou.Application.Knowledge;

public sealed record PendingDocumentUpdate(
    BlobHash BlobHash,
    ContentHash ContentHash,
    ByteSize Size,
    MimeType DetectedMimeType,
    string FileName,
    string Extension,
    string DeclaredMimeType,
    string Title,
    IReadOnlyList<string> Warnings);
