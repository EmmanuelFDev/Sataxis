namespace SATAxis.Application.Operations;

public sealed record SysUserRolesResponse(byte[] CollectionVersion, IReadOnlyList<SysUserRoleState> Items)
{
    public AccessChangeTaskDto? GovernedTask { get; init; }
}
