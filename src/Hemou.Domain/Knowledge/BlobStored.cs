using Hemou.SharedKernel;

namespace Hemou.Domain.Knowledge;

public sealed record BlobStored(
    BlobHash Hash,
    ByteSize Size,
    MimeType MimeType,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
