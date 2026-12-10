namespace SATAxis.Application.Operations;

public sealed record AccessRemediationApprovalDecisionRequest(
    string? Comment = null, Guid? WorkflowId = null, int? ExpectedLevel = null, Guid? ObligationId = null, Guid? CycleId = null, string? RowVersion = null);
