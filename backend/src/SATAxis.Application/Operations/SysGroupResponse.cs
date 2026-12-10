using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record SysGroupResponse(
    Guid Id,
    string Code,
    string Name,
    string Description,
    string GroupSource,
    string ExternalAccountName,
    bool IsActive,
    bool IsSystemGroup,
    bool DeletionPending = false,
    Guid? DeletionTaskId = null
)
{
    public byte[] RowVersion { get; init; } = [];
    public IReadOnlyCollection<Guid> SysRoleIds { get; init; } = [];
    public byte[] SysRoleCollectionVersion { get; init; } = [];
    public IReadOnlyCollection<Guid> SysUserIds { get; init; } = [];
    public byte[] SysUserCollectionVersion { get; init; } = [];
    public IReadOnlyList<SysUserAssignmentState> AssignedUsers { get; init; } = [];
    public IReadOnlyList<SysGroupRoleState> AssignedRoles { get; init; } = [];
    public bool CreationPending { get; init; }
    public AccessChangeTaskDto? GovernedTask { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
}
