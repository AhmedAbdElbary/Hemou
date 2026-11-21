using Hemou.Application.Conversation;
using Microsoft.Extensions.Options;

namespace Hemou.Api.Configuration;

public sealed class ConfiguredConversationRagSettingsProvider(IOptions<ChatSettings> options)
    : IConversationRagSettingsProvider
{
    public ConversationRagSettings GetSettings()
    {
        var s = options.Value;
        return new ConversationRagSettings(
            s.ContextWindowTokens,
            s.OutputReserveTokens,
            s.MaxHistoryTokens,
            s.AbstentionRerankerThreshold,
            s.AbstentionFallbackMinVectorScore,
            s.AbstentionFallbackRequireKeywordHit,
            s.MaxToolCallsPerTurn,
            s.MaxToolResultTokens);
    }
}
