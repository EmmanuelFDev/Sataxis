using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public sealed record AccessImpactRequest(
    bool Execute = true,
    bool DryRun = false,
    string Reason = "",
    bool Force = false,
    string IdempotencyKey = "",
    [property: JsonIgnore] IReadOnlyCollection<Guid>? RemovedTechnicalPermissionIds = null,
    [property: JsonIgnore] ExecutionQueueEvidenceContext? ExecutionQueueContext = null,
    [property: JsonIgnore] long? InternalOriginExecutionQueueItemId = null,
    [property: JsonIgnore] IReadOnlyCollection<Guid>? AffectedTechnicalPermissionIds = null,
    [property: JsonIgnore] PolicyAccessReconciliationScope? ReconciliationScope = null,
    [property: JsonIgnore] bool SynchronizePhysicalState = false,
    [property: JsonIgnore] AccountAccessSynchronizationSelection? SynchronizationSelection = null,
    [property: JsonIgnore] OperationReasonContext? InternalOperationReasonContext = null,
    [property: JsonIgnore] IReadOnlyList<LogicalAccountRequirementDecision>? LogicalAccountDecisions = null
);
