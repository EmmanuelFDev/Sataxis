namespace SATAxis.Application.Operations;

/// <summary>Decisión administrativa que recupera la operabilidad sin certificar el efecto externo.</summary>
public sealed record OperationalRecoveryInfo(
    int Version,
    Guid ExecutionQueueItemId,
    Guid RecoveredBySysUserId,
    DateTimeOffset RecoveredAt,
    string Reason,
    string PreviousStatus,
    bool IncidentsRemainOpen);
