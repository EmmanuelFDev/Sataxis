namespace SATAxis.Infrastructure.Data;

internal sealed record PersonPrimaryPositionSnapshot(
    long PersonId,
    long AssignmentId,
    Guid PositionId,
    string PositionName,
    DateTimeOffset ValidFrom
);
