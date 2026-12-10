using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface ISysSecurityCatalogService
{
    Task ApplyModelByInternalTaskIdAsync(long executionQueueItemId, CancellationToken cancellationToken = default);
    Task<PagedResult<SysGroupResponse>> SearchGroupsAsync(
        SecurityCatalogSearchRequest request,
        CancellationToken cancellationToken = default
    );

    Task<SysGroupResponse?> GetGroupAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<SysGroupResponse>> CreateGroupAsync(
        SaveSysGroupRequest input,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<SysGroupResponse>> UpdateGroupAsync(
        Guid id,
        PutSysGroupRequest input,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeleteGroupAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteGroupByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<SysGroupRolesResponse>> GetGroupRolesAsync(
        Guid sysGroupId,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<SysGroupRolesResponse>> SyncGroupRolesAsync(
        Guid sysGroupId,
        IReadOnlyCollection<Guid> sysRoleIds,
        byte[] collectionVersion,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );


    Task<OperationResult<PagedResult<SysRoleResponse>>> SearchRolesAsync(
        SecurityCatalogSearchRequest request,
        CancellationToken cancellationToken = default
    );

    Task<SysRoleResponse?> GetRoleAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<SysRoleResponse>> CreateRoleAsync(
        SaveSysRoleRequest input,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<SysRoleResponse>> UpdateRoleAsync(
        Guid id,
        PutSysRoleRequest input,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeleteRoleAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteRoleByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );
}
