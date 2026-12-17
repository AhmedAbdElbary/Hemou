using Hemou.Domain.Knowledge.Review;

namespace Hemou.Api.Endpoints;

public sealed record SubmitReviewDecisionRequest(
    ReviewDecision? Decision,
    string? CorrectedValue = null,
    string? DecisionNote = null,
    string? FieldName = null);
