namespace SATAxis.Application.DynamicQueries;

public sealed class LaborRoleTechnicalPermissionRequirementDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid LaborRoleId { get; init; }
    public Guid TechnicalPermissionId { get; init; }
    public LaborRoleDynamicQueryDto? LaborRole { get; init; }
    public TechnicalPermissionDynamicQueryDto? TechnicalPermission { get; init; }
}
