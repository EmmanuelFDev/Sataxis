namespace SATAxis.Application.DynamicQueries;

public sealed class SysRoleDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string SysMenuPermissionsJson { get; init; } = string.Empty;
    public bool IsSystemRole { get; init; }
    public bool IsActive { get; init; }
    public IReadOnlyCollection<SysUserRoleDynamicQueryDto>? UserRoles { get; init; }
    public IReadOnlyCollection<SysGroupRoleDynamicQueryDto>? GroupRoles { get; init; }
}
