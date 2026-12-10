namespace SATAxis.Application.Operations;

public sealed record MatrixGroupResponse(Guid Id, string Code, string Name, string Description, int SortOrder,
    byte[] RowVersion, bool CreationPending, bool DeletionPending, Guid? DeletionTaskId,
    DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt)
{
    public AccessChangeTaskDto? GovernedTask { get; init; }
}
