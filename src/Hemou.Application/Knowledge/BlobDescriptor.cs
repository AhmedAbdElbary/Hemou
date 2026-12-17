using Hemou.Domain.Knowledge;

namespace Hemou.Application.Knowledge;

public sealed record BlobDescriptor(BlobHash Hash, ByteSize Size, bool AlreadyExisted);
