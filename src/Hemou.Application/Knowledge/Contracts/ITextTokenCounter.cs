namespace Hemou.Application.Knowledge.Contracts;

/// <summary>
/// Public contract for the canonical Knowledge chunk token counter, so that other contexts (e.g. Retrieval
/// <c>api_specs</c> projection) enforce the same token budgets without depending on Knowledge internals.
/// </summary>
public interface ITextTokenCounter
{
    int CountTokens(string text);
}