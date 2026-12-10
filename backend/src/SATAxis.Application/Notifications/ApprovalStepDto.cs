namespace SATAxis.Application.Notifications;

public sealed record ApprovalStepDto(int Level, string Approver, string ApproverType, string Status,
    string? DecidedBy, string? Comment, DateTimeOffset? DecidedAt)
{
    public Guid? ObligationId { get; init; }
    public Guid? CycleId { get; init; }
    public string? RowVersion { get; init; }
    public string? ApproverUsername { get; init; }
    public string? ApproverPersonName { get; init; }
    public string? ApproverAccountDisplayName { get; init; }
    public string? DecidedByPersonName { get; init; }
    public string? DecidedByAccountDisplayName { get; init; }
}
