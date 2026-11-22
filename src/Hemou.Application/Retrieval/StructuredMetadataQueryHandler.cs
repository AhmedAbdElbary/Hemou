using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Retrieval;
using Mediator;

namespace Hemou.Application.Retrieval;

public sealed class StructuredMetadataQueryHandler(
    IMetadataQueryReadStore readStore,
    IRetrievalSettingsProvider settingsProvider)
    : IQueryHandler<StructuredMetadataQuery, StructuredMetadataResult>
{
    public async ValueTask<StructuredMetadataResult> Handle(
        StructuredMetadataQuery query,
        CancellationToken cancellationToken)
    {
        if (query.CallerPrincipals.Count == 0)
            return new StructuredMetadataResult([]);

        if (!MetadataQueryAllowList.IsAllowedDocumentType(query.DocumentType))
            return new StructuredMetadataResult([], IsRejected: true, RejectionReason: $"Document type '{query.DocumentType}' is not allow-listed.");

        var predicates = new List<MetadataFilterPredicate>(query.Predicates.Count);
        foreach (var dto in query.Predicates)
        {
            if (!Enum.TryParse<MetadataFilterOperator>(dto.Operator, ignoreCase: true, out var op))
                return new StructuredMetadataResult([], IsRejected: true, RejectionReason: $"Operator '{dto.Operator}' is not supported.");

            try
            {
                predicates.Add(MetadataFilterPredicate.Create(query.DocumentType, dto.FieldName, op, dto.Value));
            }
            catch (ArgumentException ex)
            {
                return new StructuredMetadataResult([], IsRejected: true, RejectionReason: ex.Message);
            }
        }

        var maxRows = settingsProvider.GetStructuredMaxRows();
        var refDate = query.ReferenceDate ?? DateOnly.FromDateTime(DateTime.UtcNow);

        var rows = await readStore.QueryAsync(
            new StructuredMetadataReadRequest(
                query.DocumentType?.Trim(),
                predicates,
                query.CallerPrincipals,
                query.Source?.Trim(),
                query.IncludeSuperseded,
                refDate,
                maxRows),
            cancellationToken);

        return new StructuredMetadataResult(rows);
    }
}
