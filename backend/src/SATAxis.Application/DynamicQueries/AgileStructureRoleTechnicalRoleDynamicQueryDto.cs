namespace SATAxis.Application.DynamicQueries;

public sealed class AgileStructureRoleTechnicalRoleDynamicQueryDto
{
    public Guid AgileStructureRoleConfigurationId { get; init; }
    public Guid TechnicalRoleId { get; init; }
    public AgileStructureRoleConfigurationDynamicQueryDto? AgileStructureRoleConfiguration { get; init; }
    public TechnicalRoleDynamicQueryDto? TechnicalRole { get; init; }
}
