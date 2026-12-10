namespace SATAxis.Application.Operations;

public sealed record SysUserGroupsResponse(byte[] CollectionVersion, IReadOnlyList<SysUserGroupState> Items)
{
    public AccessChangeTaskDto? GovernedTask { get; init; }
}
