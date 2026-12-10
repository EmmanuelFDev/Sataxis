namespace SATAxis.Application.Operations;

public sealed record ModelChangeApprovalRequirementDto(
    string OperationType, string OperationLabel, Guid? PolicyId, string PolicyName,
    Guid? WorkflowId, string Status, int RequiredApprovalCount, int ApprovalCount,
    int? CurrentLevel, bool CanApprove, bool CanReject)
{
    public string? EntityType { get; init; }
    public string? ScopeKey { get; init; }
    public string? CurrentUserDecision { get; init; }
    public string DecisionBlockReason { get; init; } = "";
    public IReadOnlyList<Guid> EligibleObligationIds { get; init; } = [];
    public bool ResolutionBlocked { get; init; }
    public int ConfiguredLevelCount { get; init; }
    public int? RequiredDecisionCount { get; init; }
    public string? ResolutionIssue { get; init; }
    public SATAxis.Domain.Entities.ApprovalResolutionDiagnostic? ResolutionDiagnostic { get; init; }
    public IReadOnlyList<SATAxis.Application.Notifications.ApprovalStepDto> Steps { get; init; } = [];
}
