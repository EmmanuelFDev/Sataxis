using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface ISysUserSecurityAssignmentService
{
    Task ApplyModelByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default);
    Task<PagedResult<SysUserResponse>> SearchSysUsersAsync(
        SecurityCatalogSearchRequest request,
        CancellationToken cancellationToken = default
    );

    Task<SysUserResponse?> GetSysUserAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<SysUserResponse>> CreateSysUserAsync(
        SaveSysUserRequest input,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<SysUserResponse>> UpdateSysUserAsync(
        Guid id,
        PutSysUserRequest input,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<SysUserResponse>> UpdateSysUserAuthenticationAsync(
        Guid id,
        PutSysUserAuthenticationRequest input,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeleteSysUserAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ReadApprovalImpactAsync(Guid id, CancellationToken cancellationToken = default);

    Task<UseCaseResponse> ApplyDeleteSysUserByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<SysUserGroupsResponse>> GetSysGroupsAsync(
        Guid sysUserId,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<SysUserGroupsResponse>> SyncSysGroupsAsync(
        Guid sysUserId,
        IReadOnlyCollection<Guid> sysGroupIds,
        byte[] collectionVersion,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<OperationResult<SysUserRolesResponse>> GetSysRolesAsync(
        Guid sysUserId,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<SysUserRolesResponse>> SyncSysRolesAsync(
        Guid sysUserId,
        IReadOnlyCollection<Guid> sysRoleIds,
        byte[] collectionVersion,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );
}
