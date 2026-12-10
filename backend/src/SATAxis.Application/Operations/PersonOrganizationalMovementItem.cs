namespace SATAxis.Application.Operations;

public sealed record PersonOrganizationalMovementItem(
    Guid Id, Guid SourceAssignmentId, Guid TargetAssignmentId, Guid? ReturnAssignmentId,
    string SourceName, string TargetName, DateTimeOffset StartAt, DateTimeOffset? ReturnAt,
    string RowVersion, bool CanCancel, bool CanCompensate, DateTimeOffset? CancelledAt,
    DateTimeOffset? CompensatedAt, Guid TaskId, string ReturnIssue,
    DateTimeOffset? EffectiveReturnAt = null, bool CanCancelReturn = false, bool IsCurrent = false,
    bool HasReturned = false, bool ReturnCancelledByClosure = false);
