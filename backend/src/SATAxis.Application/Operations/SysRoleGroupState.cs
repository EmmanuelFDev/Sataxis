namespace SATAxis.Application.Operations;

public sealed record SysRoleGroupState(Guid Id, string Code, string Name, string Description,
    string GroupSource, bool IsActive, bool IsSystemAssignment);
