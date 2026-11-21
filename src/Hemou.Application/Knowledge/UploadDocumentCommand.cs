using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Knowledge;

public sealed record UploadDocumentCommand(
    string FileName,
    string? DeclaredContentType,
    long? ReportedLength,
    Stream Content,
    string UploaderSubject) : ICommand<Result<UploadDocumentResult>>;
