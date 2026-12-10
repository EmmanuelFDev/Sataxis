namespace SATAxis.Application.Operations;

public sealed record SysUserAssignedRoleSummary(
    Guid Id,
    string Code,
    string Name,
    bool IsSystemRole,
    bool IsActive,
    bool IsSystemAssignment
);
