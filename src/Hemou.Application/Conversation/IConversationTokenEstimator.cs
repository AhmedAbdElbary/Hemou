namespace Hemou.Application.Conversation;

public interface IConversationTokenEstimator
{
    int EstimateTokens(string? text);
}
