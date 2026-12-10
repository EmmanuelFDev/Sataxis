namespace SATAxis.Application.Operations;

public sealed record ApprovalDecisionStateDto(bool CanDecide, string BlockReason, string? CurrentUserDecision = null)
{
    public IReadOnlyList<Guid> ObligationIds { get; init; } = [];
}
