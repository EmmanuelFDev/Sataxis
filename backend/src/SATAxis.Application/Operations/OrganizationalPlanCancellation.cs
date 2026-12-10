namespace SATAxis.Application.Operations;

public sealed record OrganizationalPlanCancellation(long? MovementId, string? MovementRowVersion,
    long? ClosureQueueId, string Reason, DateTimeOffset? EffectiveAt = null,
    long? OriginalReturnAssignmentId = null, long? ReturnPreparationQueueId = null,
    OrganizationalClosureMovementPlan? ClosureMovementPlan = null,
    IReadOnlyList<AcceptedLogicalAccountDecision>? LogicalAccountDecisions = null);
