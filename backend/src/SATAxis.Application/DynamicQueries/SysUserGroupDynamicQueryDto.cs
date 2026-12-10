namespace SATAxis.Application.DynamicQueries;

public sealed class SysUserGroupDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid SysUserId { get; init; }
    public Guid SysGroupId { get; init; }
    public string Source { get; init; } = string.Empty;
    public SysUserDynamicQueryDto? SysUser { get; init; }
    public SysGroupDynamicQueryDto? SysGroup { get; init; }
}
