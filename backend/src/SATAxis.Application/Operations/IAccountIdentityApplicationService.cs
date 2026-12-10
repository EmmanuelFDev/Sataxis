using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface IAccountIdentityApplicationService
{
    Task<OperationResult<Account>> LinkPersonAsync(
        Guid accountId,
        Guid personId,
        CancellationToken cancellationToken = default,
        byte[]? expectedRowVersion = null,
        string? operationReason = null
    );

    Task<OperationResult<Account>> UnlinkPersonAsync(
        Guid accountId,
        CancellationToken cancellationToken = default,
        byte[]? expectedRowVersion = null,
        string? operationReason = null
    );

    Task<OperationResult<Account>> ApplyPersonChangeByInternalIdAsync(
        long internalAccountId,
        string afterJson,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );
}
