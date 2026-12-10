using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public interface ITechnicalCatalogLifecycleService
{
    Task<UseCaseResponse> DeleteTechnicalPlatformAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteTechnicalPlatformByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeleteBusinessApplicationAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteBusinessApplicationByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeleteBusinessApplicationConnectorAsync(
        Guid businessApplicationId,
        Guid connectorId,
        CancellationToken cancellationToken = default,
        Guid? deletionBatchId = null,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteBusinessApplicationConnectorByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeleteConnectorAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteConnectorByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeleteTechnicalConnectionAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteTechnicalConnectionByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ApplyDeleteAccountByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeleteTechnicalRoleAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteTechnicalRoleByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeleteTechnicalPermissionAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteTechnicalPermissionByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse?> ValidateTechnicalPlatformMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse?> ValidateBusinessApplicationMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse?> ValidateBusinessApplicationConnectorMutationAsync(
        Guid businessApplicationId,
        Guid connectorId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse?> ValidateConnectorMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse?> ValidateTechnicalConnectionMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse?> ValidateTechnicalRoleMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse?> ValidateTechnicalPermissionMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

}
