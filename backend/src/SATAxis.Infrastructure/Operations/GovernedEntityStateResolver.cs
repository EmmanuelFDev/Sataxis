using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace SATAxis.Infrastructure.Operations;

public sealed class GovernedEntityStateResolver<TEntity> : IGovernedEntityStateResolver
    where TEntity : PublicEntity
{
    private readonly SataxisDbContext _db;
    private readonly string _governedEntityType;

    public GovernedEntityStateResolver(
        SataxisDbContext db,
        string resourceType,
        string governedEntityType)
    {
        _db = db;
        ResourceType = resourceType;
        _governedEntityType = governedEntityType;
    }

    public string ResourceType { get; }

    public async Task<IReadOnlyDictionary<long, Guid>> ResolvePublicIdsAsync(
        IReadOnlyCollection<long> entityIds,
        CancellationToken cancellationToken = default)
    {
        var ids = entityIds.Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0)
            return new Dictionary<long, Guid>();

        return await _db.Set<TEntity>()
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(entity => ids.Contains(entity.Id))
            .ToDictionaryAsync(entity => entity.Id, entity => entity.PublicId, cancellationToken);
    }

    public Task<IReadOnlyList<GovernedEntityStateDto>> GetManyAsync(IReadOnlyCollection<Guid> entityIds, CancellationToken cancellationToken = default)
        => GovernedOperationSummaryQuery.CurrentStatesByEntityAsync<TEntity>(_db, _governedEntityType, entityIds, cancellationToken);

    public async Task<GovernedEntityStateDto> GetAsync(
        Guid entityId,
        CancellationToken cancellationToken = default)
    {
        var states = await GovernedOperationSummaryQuery.CurrentStatesByEntityAsync<TEntity>(
            _db,
            _governedEntityType,
            [entityId],
            cancellationToken);

        return states.SingleOrDefault()
            ?? new GovernedEntityStateDto(entityId, false, []);
    }
}
