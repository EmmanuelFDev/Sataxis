namespace SATAxis.Application.DynamicQueries;

public sealed class OrganizationUnitPositionLaborRoleDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid OrganizationUnitPositionId { get; init; }
    public Guid LaborRoleId { get; init; }
    public DateTimeOffset? ValidFrom { get; init; }
    public DateTimeOffset? ValidTo { get; init; }
    public string Status { get; init; } = string.Empty;
    public OrganizationUnitPositionDynamicQueryDto? OrganizationUnitPosition { get; init; }
    public LaborRoleDynamicQueryDto? LaborRole { get; init; }
}
