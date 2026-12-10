using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record SysGroupRoleState(
    Guid Id,
    string Code,
    string Name,
    string Description,
    bool IsSystemRole,
    bool RoleIsActive,
    bool Assigned,
    bool IsSystemAssignment
);
