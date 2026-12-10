using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record SysUserResponse(
    Guid Id,
    string Username,
    string Email,
    string DisplayName,
    string UserType,
    string AuthenticationSource,
    bool IsActive,
    Guid? PersonId,
    bool IsBootstrapUser,
    bool DeletionPending = false,
    Guid? DeletionTaskId = null
)
{
    public byte[] RowVersion { get; init; } = [];
    public bool CreationPending { get; init; }
    public AccessChangeTaskDto? GovernedTask { get; init; }
    public IReadOnlyCollection<Guid> SysGroupIds { get; init; } = [];
    public IReadOnlyCollection<Guid> SysRoleIds { get; init; } = [];
    public byte[] SysGroupCollectionVersion { get; init; } = [];
    public byte[] SysRoleCollectionVersion { get; init; } = [];
    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
    public IReadOnlyList<SysUserAssignedRoleSummary> AssignedRoles { get; init; } = [];
    public IReadOnlyList<SysUserGroupState> AssignedGroups { get; init; } = [];
}
