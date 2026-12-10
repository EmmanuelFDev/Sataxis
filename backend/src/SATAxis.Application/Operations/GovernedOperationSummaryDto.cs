using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public sealed record GovernedOperationSummaryDto(
    Guid TaskId,
    string EntityType,
    Guid? EntityId,
    string OperationType,
    string JobType,
    string Status,
    string PresentationState,
    string Summary,
    long? EntitySequence,
    Guid? PredecessorTaskId,
    string WaitingReason,
    DateTimeOffset RequestedAt,
    DateTimeOffset AvailableAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    bool IsPending,
    bool IsTerminal,
    bool Applied,
    string EffectiveState,
    string ErrorMessage,
    WorkerDispatchDecisionDto? WorkerDispatch,
    GovernedOperationChildSummaryDto ChildSummary
)
{
    public string? OperationLabel { get; init; }
    public string? ActionLabel { get; init; }
    public IReadOnlyList<GovernedOperationApprovalSummaryDto> OperationApprovals { get; init; } = [];
    public string? ElementLabel { get; init; }
    public string? ElementTypeLabel { get; init; }
    public string? CompactElementLabel { get; init; }
    /// <summary>Mensaje funcional breve para superficies compactas; no reemplaza el detalle técnico.</summary>
    public string? CompactSummary { get; init; }
    /// <summary>Resumen breve origen → destino cuando la operación representa una transición.</summary>
    public string? TransitionLabel { get; init; }
    public string? TaskKind { get; init; }
    /// <summary>Permite ofrecer gestión en esta proyección; no sustituye permisos ni capacidades de la tarea.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool CanManageFromContext { get; init; } = true;
    public OperationalRecoveryInfo? OperationalRecovery { get; init; }
    public AdministrativeClosureInfo? AdministrativeClosure { get; init; }
    public bool AllowsProfileEdit { get; init; }
    public bool BlocksEntityOperations => AdministrativeClosure is null && OperationalRecovery is null &&
        (IsPending || ChildSummary.Active > 0 || ChildSummary.VerificationPending > 0
         || PresentationState == "RequiresAttention");
}
