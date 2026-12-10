namespace SATAxis.Application.Operations;

public sealed record SysGroupRolesResponse(byte[] CollectionVersion, IReadOnlyList<SysGroupRoleState> Items)
{
    public AccessChangeTaskDto? GovernedTask { get; init; }
}
