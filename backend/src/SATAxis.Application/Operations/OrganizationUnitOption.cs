namespace SATAxis.Application.Operations;

public sealed record OrganizationUnitOption
{
    public required Guid Id { get; init; }
    public required string Code { get; init; }
    public required string Name { get; init; }
    public required string Status { get; init; }
}
