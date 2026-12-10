namespace SATAxis.Application.DynamicQueries;

public sealed class AgileStructureRoleTechnicalPermissionDynamicQueryDto
{
    public Guid AgileStructureRoleConfigurationId { get; init; }
    public Guid TechnicalPermissionId { get; init; }
    public AgileStructureRoleConfigurationDynamicQueryDto? AgileStructureRoleConfiguration { get; init; }
    public TechnicalPermissionDynamicQueryDto? TechnicalPermission { get; init; }
}
