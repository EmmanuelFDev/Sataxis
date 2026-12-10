using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface IAccessPolicyExceptionLifecycleService
{
    Task<UseCaseResponse> UpdateAsync(Guid id, PutAccessPolicyExceptionRequest request, CancellationToken cancellationToken = default);

    Task<UseCaseResponse> PatchAsync(Guid id, System.Text.Json.JsonElement payload, CancellationToken cancellationToken = default);

    Task<UseCaseResponse> SaveAsync(Guid? id, AccessPolicyException incoming, CancellationToken cancellationToken = default,
        string? operationReason = null);

    Task<UseCaseResponse> RequestChangeAsync(
        Guid? id,
        AccessPolicyException incoming,
        AccessPolicyExceptionChangeContext? context = null,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> RevokeAsync(
        Guid id,
        string? reason,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ApplyRevokeByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ApplyChangeByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse?> ValidateMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

}
