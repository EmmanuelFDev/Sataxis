namespace SATAxis.Application.Operations;

public sealed record ExternalOutcomeRecoveryApproval(
    Guid OriginalExecutionQueueItemId,
    string OriginalRowVersion,
    Guid ReviewedBySysUserId,
    DateTimeOffset RequestedAt,
    string Reason,
    string EvidenceReference);
