namespace SATAxis.Application.DynamicQueries;

public sealed class SysUserRoleDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid SysUserId { get; init; }
    public Guid SysRoleId { get; init; }
    public bool IsSystemAssignment { get; init; }
    public SysUserDynamicQueryDto? SysUser { get; init; }
    public SysRoleDynamicQueryDto? SysRole { get; init; }
}
