namespace SATAxis.Application.DynamicQueries;

public sealed class PositionLaborRoleDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid PositionId { get; init; }
    public Guid LaborRoleId { get; init; }
    public string Status { get; init; } = string.Empty;
    public PositionDynamicQueryDto? Position { get; init; }
    public LaborRoleDynamicQueryDto? LaborRole { get; init; }
}
