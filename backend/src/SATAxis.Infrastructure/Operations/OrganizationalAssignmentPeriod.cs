namespace SATAxis.Infrastructure.Operations;

internal sealed record OrganizationalAssignmentPeriod(Guid Id, Guid OrganizationUnitPositionId, bool IsPrimary,
    DateTimeOffset ValidFrom, DateTimeOffset? ValidTo, string? ClosureReason, Guid? ContinuationOfAssignmentId);
