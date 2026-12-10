namespace SATAxis.Application.Operations;

public sealed record GovernedOperationChildSummaryDto(
    int Total,
    int Active,
    int Failed,
    int Completed,
    int Cancelled
)
{
    public int Rejected { get; init; }
    public int VerificationPending { get; init; }
}
