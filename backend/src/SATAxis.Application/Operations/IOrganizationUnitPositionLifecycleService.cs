using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public interface IOrganizationUnitPositionLifecycleService
{
    Task<UseCaseResponse> CreateAsync(
        CreateOrganizationUnitPositionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> CreateBulkAsync(
        BulkCreateOrganizationUnitPositionsRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> GetLaborRolesAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> GetEditorSnapshotAsync(
        Guid organizationUnitId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> SyncLaborRolesAsync(
        Guid id,
        SyncOrganizationUnitPositionLaborRolesRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ApplyLaborRoleChangeByInternalIdAsync(
        long internalId,
        string afterJson,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default, string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );
}
