namespace SATAxis.Application.DynamicQueries;

public sealed class SysGroupDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string GroupSource { get; init; } = string.Empty;
    public string ExternalAccountName { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public IReadOnlyCollection<SysUserGroupDynamicQueryDto>? UserGroups { get; init; }
    public IReadOnlyCollection<SysGroupRoleDynamicQueryDto>? GroupRoles { get; init; }
}
