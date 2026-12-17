namespace Hemou.Application.Conversation;

public sealed class CharsPerTokenEstimator : IConversationTokenEstimator
{
    private const double CharsPerToken = 3.5;
    private const double SafetyMargin = 1.05;

    public int EstimateTokens(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return 0;

        return (int)Math.Ceiling((text.Length / CharsPerToken) * SafetyMargin);
    }
}
