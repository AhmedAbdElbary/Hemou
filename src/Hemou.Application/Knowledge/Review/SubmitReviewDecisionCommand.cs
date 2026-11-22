using Hemou.Application.Common;
using Hemou.Domain.Knowledge.Review;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Knowledge.Review;

public sealed record SubmitReviewDecisionCommand(
    Guid ReviewItemId,
    ReviewDecision Decision,
    string Reviewer,
    string? CorrectedValue,
    string? DecisionNote,
    string? FieldName,
    IReadOnlyCollection<string> CallerPrincipals)
    : ICommand<Result<ReviewItemDto>>, ITransactionalCommand, IValidatableCommand
{
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();

        if (ReviewItemId == Guid.Empty)
            errors["reviewItemId"] = ["ReviewItemId is required."];

        if (string.IsNullOrWhiteSpace(Reviewer))
            errors["reviewer"] = ["Reviewer is required."];

        if (Decision == ReviewDecision.Correct && string.IsNullOrWhiteSpace(CorrectedValue))
            errors["correctedValue"] = ["CorrectedValue is required when decision is Correct."];

        return errors;
    }
}
