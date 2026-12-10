namespace SATAxis.Application.Agile;

public sealed record PersonAgileAssignmentBucketCounts(int Current, int Scheduled, int History)
{
    public int Total => checked(Current + Scheduled + History);
}

public sealed record PersonAgileAssignmentTablePage(
    IReadOnlyList<PersonAgileRoleAssignmentItem> Items,
    int Total,
    int Page,
    int PageSize,
    PersonAgileAssignmentBucketCounts Counts,
    DateTimeOffset? NextValidityBoundary
);
