using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public sealed record AccessModelPersonReconciliationRequest(
    long PersonId,
    string Operation,
    long? PositionId,
    bool Execute,
    bool DryRun,
    string Reason,
    string IdempotencyKey,
    IReadOnlyCollection<Guid>? RemovedTechnicalPermissionIds = null,
    IReadOnlyCollection<Guid>? AffectedTechnicalPermissionIds = null,
    PolicyAccessReconciliationScope? ReconciliationScope = null,
    string Action = "Reconciliar acceso individual",
    string PersonName = "Identidad afectada",
    [property: JsonPropertyName("reasonContext")] OperationReasonContext? ReasonContext = null
);
