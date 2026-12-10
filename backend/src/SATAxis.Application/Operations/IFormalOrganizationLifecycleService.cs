using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface IFormalOrganizationLifecycleService
{
    Task<UseCaseResponse> DeleteOrganizationUnitAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteOrganizationUnitByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ApplyOrganizationUnitStateChangeByInternalIdAsync(
        long internalId,
        string afterJson,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeletePositionAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeletePositionByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeleteLaborRoleAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteLaborRoleByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ReadPersonLifecycleImpactAsync(Guid id, CancellationToken cancellationToken = default);

    Task<UseCaseResponse> DeletePersonAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null,
        string? linkedUserAction = null,
        bool canManageLinkedUser = false,
        Guid? actor = null
    );

    Task<UseCaseResponse> ApplyDeletePersonByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ApplyPersonStateChangeByInternalIdAsync(
        long internalId,
        string afterJson,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task ApplyPersonProfileByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default);

    Task<UseCaseResponse> DeleteOrganizationUnitTypeAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteOrganizationUnitTypeByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeleteBusinessProcessAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteBusinessProcessByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeleteCostCenterAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteCostCenterByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse?> ValidateCostCenterAsync(
        CostCenter input,
        long? currentId = null,
        IReadOnlyCollection<long>? finalPersonIds = null,
        CancellationToken cancellationToken = default
    );
    Task<UseCaseResponse?> ValidatePersonCostCenterAsync(
        long? companyId,
        long? costCenterId,
        CancellationToken cancellationToken = default
    );
}
