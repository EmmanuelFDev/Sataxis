using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public interface IFormalOrganizationRelationshipLifecycleService
{
    Task<UseCaseResponse> SavePositionLaborRoleAsync(
        Guid? id, SavePositionLaborRoleRequest request, CancellationToken cancellationToken = default);

    Task<UseCaseResponse> DeletePositionLaborRoleByInternalIdAsync(
        long internalId,
        CancellationToken cancellationToken = default, string? operationReason = null
    );

    Task<UseCaseResponse> DeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(
        long internalId,
        CancellationToken cancellationToken = default, string? operationReason = null
    );

    Task<UseCaseResponse> DeletePersonAdditionalLaborRoleAssignmentByInternalIdAsync(
        long internalId,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<FormalOrganizationRelationshipDeletionResult> ApplyDeletePositionLaborRoleByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<FormalOrganizationRelationshipDeletionResult> ApplyDeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ApplyDeletePersonAdditionalLaborRoleAssignmentByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ApplyPositionLaborRoleChangeByInternalIdAsync(
        long internalId,
        string afterJson,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

}
