namespace SATAxis.Application.DynamicQueries;

public sealed class LaborRoleTechnicalRoleRequirementDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid LaborRoleId { get; init; }
    public Guid TechnicalRoleId { get; init; }
    public LaborRoleDynamicQueryDto? LaborRole { get; init; }
    public TechnicalRoleDynamicQueryDto? TechnicalRole { get; init; }
}
