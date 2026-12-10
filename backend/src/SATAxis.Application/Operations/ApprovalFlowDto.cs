namespace SATAxis.Application.Operations;

public sealed record ApprovalFlowDto(Guid WorkflowId, string OperationLabel, string PolicyName, string Status,
    int RequiredApprovalCount, int ApprovalCount, int CurrentLevel, bool CanApprove, bool CanReject,
    string? CurrentUserDecision, string DecisionBlockReason)
{
    public IReadOnlyList<Guid> EligibleObligationIds { get; init; } = [];
    public bool ResolutionBlocked { get; init; }
    public int ConfiguredLevelCount { get; init; }
    public int? RequiredDecisionCount { get; init; }
    public string? ResolutionIssue { get; init; }
    public SATAxis.Domain.Entities.ApprovalResolutionDiagnostic? ResolutionDiagnostic { get; init; }
    public IReadOnlyList<SATAxis.Application.Notifications.ApprovalStepDto> Steps { get; init; } = [];
}

public sealed record ApprovalCycleHistoryDto(Guid Id, DateTimeOffset StartedAt, DateTimeOffset? EndedAt,
    IReadOnlyList<ApprovalFlowDto> Flows);
