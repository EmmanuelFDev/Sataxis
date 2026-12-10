using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface ICrudService<TEntity> where TEntity : BaseEntity
{
    Task<PagedResult<TEntity>> ListAsync(
        PagedRequest request,
        CancellationToken cancellationToken = default
    );

    Task<TEntity?> GetByInternalIdAsync(
        long internalId,
        CancellationToken cancellationToken = default
    );

    Task<TEntity?> GetByPublicIdAsync(
        Guid publicId,
        CancellationToken cancellationToken = default
    );

    Task<TEntity> CreateAsync(
        TEntity entity,
        CancellationToken cancellationToken = default,
        OperationAuditReason? auditReason = null
    );

    Task<TEntity?> UpdateByInternalIdAsync(
        long internalId,
        TEntity incoming,
        CancellationToken cancellationToken = default,
        UpdateIntent? updateIntent = null,
        OperationAuditReason? auditReason = null
    );

}
