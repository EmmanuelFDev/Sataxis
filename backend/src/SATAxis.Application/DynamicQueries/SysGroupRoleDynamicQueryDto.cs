namespace SATAxis.Application.DynamicQueries;

public sealed class SysGroupRoleDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid SysGroupId { get; init; }
    public Guid SysRoleId { get; init; }
    public bool IsSystemAssignment { get; init; }
    public SysGroupDynamicQueryDto? SysGroup { get; init; }
    public SysRoleDynamicQueryDto? SysRole { get; init; }
}
