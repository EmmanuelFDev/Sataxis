namespace SATAxis.Application.Operations;

/// <summary>Resuelve la reserva física; no convierte el intento fallido en exitoso ni autoriza su repetición.</summary>
public sealed record ExternalOutcomeRecoveryInfo(
    int Version,
    Guid OriginalExecutionQueueItemId,
    Guid ObservationExecutionQueueItemId,
    Guid ReviewedBySysUserId,
    DateTimeOffset ReviewedAt,
    string TargetFingerprint,
    bool ObservedPresent,
    string Reason,
    string EvidenceReference);
