using Hemou.Domain.Conversation;

namespace Hemou.Domain.Tests;

public sealed class ConversationAggregateTests
{
    [Fact]
    public void RenameAndDelete_ByNonOwner_ThrowsUnauthorizedAccessException()
    {
        var conv = Conversation.Conversation.Create(Guid.NewGuid(), "user:alice", "Piping Q&A");

        Assert.Throws<UnauthorizedAccessException>(() => conv.Rename("user:bob", "Hijacked"));
        Assert.Throws<UnauthorizedAccessException>(() => conv.EnsureCanDelete("user:bob"));
        Assert.Throws<UnauthorizedAccessException>(() => conv.AppendUserMessage("user:bob", Guid.NewGuid(), "Hello"));

        conv.Rename("user:alice", "Renamed Q&A");
        Assert.Equal("Renamed Q&A", conv.Title);
        conv.EnsureCanDelete("user:alice");
    }

    [Fact]
    public void AppendAssistantMessage_WithUngroundedCitationChunkId_ThrowsInvalidOperationException()
    {
        var conv = Conversation.Conversation.Create(Guid.NewGuid(), "user:alice", "Weld Spec");
        var verifiedChunkId = Guid.NewGuid();
        var fabricatedChunkId = Guid.NewGuid();

        var ungroundedCitation = new Citation(
            fabricatedChunkId,
            Guid.NewGuid(),
            "SP-200",
            "SP-200",
            "C01",
            "4.2",
            3,
            null,
            null,
            null,
            null,
            "100% RT");

        Assert.Throws<InvalidOperationException>(() =>
            conv.AppendAssistantMessage(
                "user:alice",
                Guid.NewGuid(),
                "Answer [1]",
                [ungroundedCitation],
                new HashSet<Guid> { verifiedChunkId }));
    }

    [Fact]
    public void AppendAssistantMessage_WithVerifiedCitation_SucceedsAndRaisesEvents()
    {
        var conv = Conversation.Conversation.Create(Guid.NewGuid(), "user:alice", "Weld Spec");
        var verifiedChunkId = Guid.NewGuid();

        var citation = new Citation(
            verifiedChunkId,
            Guid.NewGuid(),
            "SP-200",
            "SP-200",
            "C01",
            "4.2",
            3,
            0.1,
            0.2,
            0.8,
            0.3,
            "100% RT");

        conv.AppendUserMessage("user:alice", Guid.NewGuid(), "What is required?");
        conv.AppendAssistantMessage(
            "user:alice",
            Guid.NewGuid(),
            "100% RT [1].",
            [citation],
            new HashSet<Guid> { verifiedChunkId });

        Assert.Equal(2, conv.Messages.Count);
        Assert.Single(conv.Messages[1].Citations);
        Assert.Equal(3, conv.DomainEvents.Count); // Created + 2 Appended
    }
}
