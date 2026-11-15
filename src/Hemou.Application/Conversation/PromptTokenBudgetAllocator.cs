namespace Hemou.Application.Conversation;

public sealed class PromptTokenBudgetAllocator(IConversationTokenEstimator tokenEstimator)
{
    public AllocatedPromptBudget Allocate(
        string systemPrompt,
        IReadOnlyList<ConversationTurnInput> history,
        string userQuestion,
        IReadOnlyList<PackedEvidenceChunk> chunks,
        string? structuredRowsText,
        ConversationRagSettings settings)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(chunks);
        ArgumentNullException.ThrowIfNull(settings);

        var framingTokens = tokenEstimator.EstimateTokens(RagPromptBuilder.FramingSample);
        var fixedTokens =
            settings.OutputReserveTokens +
            framingTokens +
            tokenEstimator.EstimateTokens(systemPrompt) +
            tokenEstimator.EstimateTokens(userQuestion);

        var available = Math.Max(0, settings.ContextWindowTokens - fixedTokens);

        // 1. Pack most recent conversation history up to min(MaxHistoryTokens, available / 2 when evidence exists)
        var hasEvidence = chunks.Count > 0 || !string.IsNullOrWhiteSpace(structuredRowsText);
        var historyCap = hasEvidence
            ? Math.Min(settings.MaxHistoryTokens, available / 2)
            : Math.Min(settings.MaxHistoryTokens, available);

        var includedHistory = new List<ConversationTurnInput>();
        var historyTokens = 0;
        for (var i = history.Count - 1; i >= 0; i--)
        {
            var turn = history[i];
            var turnCost = tokenEstimator.EstimateTokens(turn.Content) + 6;
            if (historyTokens + turnCost > historyCap)
                break;

            includedHistory.Add(turn);
            historyTokens += turnCost;
        }
        includedHistory.Reverse();

        var remaining = Math.Max(0, available - historyTokens);

        // 2. Pack structured rows if present (truncate line-by-line if oversized)
        string? includedStructured = null;
        if (!string.IsNullOrWhiteSpace(structuredRowsText) && remaining > 0)
        {
            var structTokens = tokenEstimator.EstimateTokens(structuredRowsText);
            if (structTokens <= remaining)
            {
                includedStructured = structuredRowsText;
                remaining -= structTokens;
            }
            else
            {
                var lines = structuredRowsText.Split('\n');
                var kept = new List<string>();
                var used = 0;
                foreach (var line in lines)
                {
                    var lineCost = tokenEstimator.EstimateTokens(line) + 1;
                    if (used + lineCost > remaining)
                        break;
                    kept.Add(line);
                    used += lineCost;
                }

                if (kept.Count > 0)
                {
                    includedStructured = string.Join('\n', kept);
                    remaining -= used;
                }
            }
        }

        // 3. Pack evidence chunks + citation metadata within remaining budget
        var includedChunks = new List<PackedEvidenceChunk>();
        var chunkTokens = 0;
        foreach (var chunk in chunks)
        {
            var cost = tokenEstimator.EstimateTokens(chunk.CitationHeader) +
                       tokenEstimator.EstimateTokens(chunk.Content) + 12;
            if (chunkTokens + cost > remaining)
                break;

            includedChunks.Add(chunk);
            chunkTokens += cost;
        }

        var totalUsed = fixedTokens + historyTokens +
                        tokenEstimator.EstimateTokens(includedStructured) + chunkTokens;

        return new AllocatedPromptBudget(
            includedHistory,
            includedChunks,
            includedStructured,
            totalUsed);
    }
}
