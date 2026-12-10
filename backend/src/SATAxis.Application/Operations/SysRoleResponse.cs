using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record SysRoleResponse(
    Guid Id,
    string Code,
    string Name,
    string Description,
    string SysMenuPermissionsJson,
    bool IsSystemRole,
    bool IsActive,
    bool DeletionPending = false,
    Guid? DeletionTaskId = null,
    int DirectUserCount = 0,
    int GroupCount = 0
)
{
    public byte[] RowVersion { get; init; } = [];
    public IReadOnlyCollection<string> ResourcePermissionKeys { get; init; } = [];
    public IReadOnlyCollection<Guid> SysUserIds { get; init; } = [];
    public IReadOnlyCollection<Guid> SysGroupIds { get; init; } = [];
    public byte[] SysUserCollectionVersion { get; init; } = [];
    public byte[] SysGroupCollectionVersion { get; init; } = [];
    public IReadOnlyList<SysUserAssignmentState> AssignedUsers { get; init; } = [];
    public IReadOnlyList<SysRoleGroupState> AssignedGroups { get; init; } = [];
    public bool CreationPending { get; init; }
    public AccessChangeTaskDto? GovernedTask { get; init; }
    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
}
