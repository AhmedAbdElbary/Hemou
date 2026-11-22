using Hemou.Application.Retrieval.Contracts;
using Mediator;

namespace Hemou.Application.Conversation;

public sealed class GetConversationQueryHandler(
    IConversationReadStore readStore,
    IChunkAclVerifier chunkAclVerifier)
    : IQueryHandler<GetConversationQuery, ConversationDetailDto?>
{
    private const string RedactedNotice = "[Content redacted: source access revoked]";

    public async ValueTask<ConversationDetailDto?> Handle(
        GetConversationQuery query,
        CancellationToken cancellationToken)
    {
        var principals = query.CallerPrincipals.Where(p => !string.IsNullOrWhiteSpace(p)).ToArray();
        if (principals.Length == 0)
            return null;

        var detail = await readStore.GetAsync(query.ConversationId, principals[0], cancellationToken);
        if (detail is null)
            return null;

        var allChunkIds = detail.Messages
            .SelectMany(m => m.Citations)
            .Select(c => c.ChunkId)
            .Distinct()
            .ToArray();

        if (allChunkIds.Length == 0)
            return detail;

        var authorizedChunkIds = await chunkAclVerifier.FilterAuthorizedChunkIdsAsync(
            allChunkIds,
            principals,
            cancellationToken);

        var filteredMessages = new List<ConversationMessageDto>(detail.Messages.Count);
        foreach (var msg in detail.Messages)
        {
            if (msg.Citations.Count == 0)
            {
                filteredMessages.Add(msg);
                continue;
            }

            var visibleCitations = msg.Citations
                .Where(c => authorizedChunkIds.Contains(c.ChunkId))
                .ToArray();

            var hasRevoked = visibleCitations.Length < msg.Citations.Count;
            filteredMessages.Add(msg with
            {
                Content = hasRevoked ? RedactedNotice : msg.Content,
                Citations = visibleCitations
            });
        }

        return detail with { Messages = filteredMessages };
    }
}
