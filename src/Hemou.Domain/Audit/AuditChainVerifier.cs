namespace Hemou.Domain.Audit;

public static class AuditChainVerifier
{
    public const string ValidMessage = "chain valid";
    public const string ValidPayloadExpiredMessage = "chain valid; payload expired/unavailable";

    public static AuditVerificationResult Verify(IReadOnlyList<AuditVerificationEntry> orderedEntries)
    {
        ArgumentNullException.ThrowIfNull(orderedEntries);

        if (orderedEntries.Count == 0)
        {
            return new AuditVerificationResult(
                AuditChainStatus.Broken,
                "Audit chain is empty; genesis entry is missing.",
                0,
                0,
                0);
        }

        var expectedGenesis = AuditEntry.CreateGenesis();
        var missingPayloads = 0;

        for (var i = 0; i < orderedEntries.Count; i++)
        {
            var item = orderedEntries[i];
            var entry = item.Entry;

            if (entry.SequenceNumber != i)
            {
                return new AuditVerificationResult(
                    AuditChainStatus.Broken,
                    $"Sequence gap or mismatch at index {i}: found sequence {entry.SequenceNumber}.",
                    i,
                    missingPayloads,
                    i);
            }

            if (i == 0)
            {
                if (entry.Id != expectedGenesis.Id ||
                    entry.SourceEventId != expectedGenesis.SourceEventId ||
                    entry.PrevHash != ChainHash.Zero ||
                    entry.EntryHash != expectedGenesis.EntryHash ||
                    entry.PayloadDigest != expectedGenesis.PayloadDigest)
                {
                    return new AuditVerificationResult(
                        AuditChainStatus.Broken,
                        "Genesis entry does not match canonical genesis definition.",
                        0,
                        missingPayloads,
                        0);
                }
            }
            else
            {
                var prev = orderedEntries[i - 1].Entry;
                if (entry.PrevHash != prev.EntryHash)
                {
                    return new AuditVerificationResult(
                        AuditChainStatus.Broken,
                        $"Previous hash mismatch at sequence {entry.SequenceNumber}.",
                        i,
                        missingPayloads,
                        entry.SequenceNumber);
                }
            }

            var recomputedHash = AuditCanonicalSerializer.ComputeEntryHash(
                entry.ChainVersion,
                entry.SequenceNumber,
                entry.Id.Value,
                entry.OccurredAtUtc,
                entry.ActorPrincipal,
                entry.ActionType,
                entry.CorrelationId,
                entry.ResourceId,
                entry.SourceEventId,
                entry.PayloadDigest,
                entry.PrevHash);

            if (recomputedHash != entry.EntryHash)
            {
                return new AuditVerificationResult(
                    AuditChainStatus.Broken,
                    $"Entry hash mismatch at sequence {entry.SequenceNumber}.",
                    i,
                    missingPayloads,
                    entry.SequenceNumber);
            }

            if (item.SurvivingPayloadJson is not null)
            {
                var recomputedDigest = AuditCanonicalSerializer.ComputePayloadDigest(item.SurvivingPayloadJson);
                if (recomputedDigest != entry.PayloadDigest)
                {
                    return new AuditVerificationResult(
                        AuditChainStatus.Broken,
                        $"Payload digest mismatch at sequence {entry.SequenceNumber}.",
                        i,
                        missingPayloads,
                        entry.SequenceNumber);
                }
            }
            else if (i > 0)
            {
                missingPayloads++;
            }
        }

        if (missingPayloads > 0)
        {
            return new AuditVerificationResult(
                AuditChainStatus.ValidPayloadExpired,
                ValidPayloadExpiredMessage,
                orderedEntries.Count,
                missingPayloads);
        }

        return new AuditVerificationResult(
            AuditChainStatus.Valid,
            ValidMessage,
            orderedEntries.Count,
            0);
    }
}
