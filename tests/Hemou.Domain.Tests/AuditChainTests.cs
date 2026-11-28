using Hemou.Domain.Audit;

namespace Hemou.Domain.Tests;

public sealed class AuditChainTests
{
    [Fact]
    public void CreateGenesis_MatchesMigration0010ConstantHash()
    {
        var genesis = AuditEntry.CreateGenesis();

        Assert.Equal(0, genesis.SequenceNumber);
        Assert.Equal(ChainHash.Zero, genesis.PrevHash);
        Assert.Equal("208f7ccd949aa19ef6394ae3342e7b7c8a0d37519f0da09f9b45b45ffccb8ad7", genesis.EntryHash.Value);
    }

    [Fact]
    public void CanonicalSerializer_TruncatesToMicroseconds_ToMatchPostgresTimestamptz()
    {
        var t1 = new DateTimeOffset(2026, 12, 1, 10, 15, 30, TimeSpan.Zero).AddTicks(1234); // 123.4 us
        var t2 = new DateTimeOffset(2026, 12, 1, 10, 15, 30, TimeSpan.Zero).AddTicks(1230); // 123.0 us
        var id = Guid.NewGuid();
        var srcId = Guid.NewGuid();
        var digest = AuditCanonicalSerializer.ComputePayloadDigest("{\"a\":1}");

        var h1 = AuditCanonicalSerializer.ComputeEntryHash(1, 1, id, t1, "user:1", "ChatTurnCompleted", "corr-1", "conv:1", srcId, digest, ChainHash.Zero);
        var h2 = AuditCanonicalSerializer.ComputeEntryHash(1, 1, id, t2, "user:1", "ChatTurnCompleted", "corr-1", "conv:1", srcId, digest, ChainHash.Zero);

        Assert.Equal(h1, h2);
    }

    [Fact]
    public void Verify_DetectsSourceEventIdTamper()
    {
        var genesis = AuditEntry.CreateGenesis();
        var digest = AuditCanonicalSerializer.ComputePayloadDigest("{\"ok\":true}");
        var entry1 = AuditEntry.AppendNext(
            1,
            AuditEntryId.New(),
            DateTimeOffset.UtcNow,
            "user:alice",
            "ReadToolInvoked",
            "corr-1",
            "tool:get_doc",
            Guid.NewGuid(),
            digest,
            genesis.EntryHash);

        var tamperedSource = AuditEntry.Rehydrate(
            entry1.Id,
            entry1.SequenceNumber,
            entry1.OccurredAtUtc,
            entry1.ActorPrincipal,
            entry1.ActionType,
            entry1.CorrelationId,
            entry1.ResourceId,
            Guid.NewGuid(), // changed source_event_id
            entry1.PayloadDigest,
            entry1.PrevHash,
            entry1.EntryHash,
            entry1.ChainVersion);

        var result = AuditChainVerifier.Verify([
            new AuditVerificationEntry(genesis, null),
            new AuditVerificationEntry(tamperedSource, "{\"ok\":true}")
        ]);

        Assert.Equal(AuditChainStatus.Broken, result.Status);
        Assert.Equal(1, result.BrokenAtSequence);
    }

    [Fact]
    public void Verify_DetectsMetadataTamper_PayloadTamper_SequenceGap_AndExpiredPayload()
    {
        var genesis = AuditEntry.CreateGenesis();
        const string payload1 = "{\"tool\":\"get_doc\"}";
        var digest1 = AuditCanonicalSerializer.ComputePayloadDigest(payload1);
        var entry1 = AuditEntry.AppendNext(
            1,
            AuditEntryId.New(),
            DateTimeOffset.UtcNow,
            "user:alice",
            "ReadToolInvoked",
            "corr-1",
            "tool:get_doc",
            Guid.NewGuid(),
            digest1,
            genesis.EntryHash);

        const string payload2 = "{\"tool\":\"create_cr\"}";
        var digest2 = AuditCanonicalSerializer.ComputePayloadDigest(payload2);
        var entry2 = AuditEntry.AppendNext(
            2,
            AuditEntryId.New(),
            DateTimeOffset.UtcNow.AddSeconds(1),
            "user:bob",
            "WriteToolExecuted",
            "corr-2",
            "cr:1",
            Guid.NewGuid(),
            digest2,
            entry1.EntryHash);

        // 1. Valid chain
        var valid = AuditChainVerifier.Verify([
            new AuditVerificationEntry(genesis, null),
            new AuditVerificationEntry(entry1, payload1),
            new AuditVerificationEntry(entry2, payload2)
        ]);
        Assert.Equal(AuditChainStatus.Valid, valid.Status);
        Assert.Equal(AuditChainVerifier.ValidMessage, valid.Message);

        // 2. Payload expired (null surviving payload on seq 1)
        var expired = AuditChainVerifier.Verify([
            new AuditVerificationEntry(genesis, null),
            new AuditVerificationEntry(entry1, null),
            new AuditVerificationEntry(entry2, payload2)
        ]);
        Assert.Equal(AuditChainStatus.ValidPayloadExpired, expired.Status);
        Assert.Equal(AuditChainVerifier.ValidPayloadExpiredMessage, expired.Message);
        Assert.Equal(1, expired.MissingPayloads);

        // 3. Payload tamper on seq 2
        var tamperedPayload = AuditChainVerifier.Verify([
            new AuditVerificationEntry(genesis, null),
            new AuditVerificationEntry(entry1, payload1),
            new AuditVerificationEntry(entry2, "{\"tool\":\"tampered\"}")
        ]);
        Assert.Equal(AuditChainStatus.Broken, tamperedPayload.Status);
        Assert.Equal(2, tamperedPayload.BrokenAtSequence);

        // 4. Metadata tamper on seq 1
        var tamperedMetaEntry1 = AuditEntry.Rehydrate(
            entry1.Id,
            entry1.SequenceNumber,
            entry1.OccurredAtUtc,
            "user:mallory",
            entry1.ActionType,
            entry1.CorrelationId,
            entry1.ResourceId,
            entry1.SourceEventId,
            entry1.PayloadDigest,
            entry1.PrevHash,
            entry1.EntryHash,
            entry1.ChainVersion);

        var tamperedMeta = AuditChainVerifier.Verify([
            new AuditVerificationEntry(genesis, null),
            new AuditVerificationEntry(tamperedMetaEntry1, payload1),
            new AuditVerificationEntry(entry2, payload2)
        ]);
        Assert.Equal(AuditChainStatus.Broken, tamperedMeta.Status);
        Assert.Equal(1, tamperedMeta.BrokenAtSequence);

        // 5. Sequence gap
        var gap = AuditChainVerifier.Verify([
            new AuditVerificationEntry(genesis, null),
            new AuditVerificationEntry(entry2, payload2)
        ]);
        Assert.Equal(AuditChainStatus.Broken, gap.Status);
        Assert.Equal(1, gap.BrokenAtSequence);
    }
}
