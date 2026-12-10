namespace SATAxis.Application.Operations;

public sealed record RecipientRetirementResult(
    string State,
    string PhysicalCoverage,
    int TargetCount,
    int VerifiedTargetCount,
    string Message,
    IReadOnlyList<Guid> RemediationTaskIds);
