using SATAxis.Application.Common;

namespace SATAxis.Application.Lookups;

public interface IEnterpriseLookupService
{
    Task<PagedResult<EnterpriseLookupItem>> SearchByInternalIdsAsync(
        string kind,
        string? search,
        int page,
        int pageSize,
        IReadOnlyCollection<long>? internalRestrictIds = null,
        CancellationToken cancellationToken = default,
        long? internalTechnicalPlatformId = null,
        long? internalBusinessApplicationId = null,
        bool activeOnly = false
    );

    Task<IReadOnlyList<EnterpriseLookupItem>> GetByInternalIdsAsync(
        string kind,
        IReadOnlyCollection<long> internalIds,
        CancellationToken cancellationToken = default,
        bool activeOnly = false
    );

    Task<PagedResult<EnterpriseLookupItem>> SearchByPublicIdsAsync(
        string kind,
        string? search,
        int page,
        int pageSize,
        IReadOnlyCollection<Guid>? restrictIds = null,
        CancellationToken cancellationToken = default,
        Guid? technicalPlatformId = null,
        Guid? businessApplicationId = null
    );

    Task<IReadOnlyList<EnterpriseLookupItem>> GetByPublicIdsAsync(
        string kind,
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken = default,
        bool activeOnly = false
    );
}
