using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

public sealed class GovernancePolicyStateResolver<TEntity>(SataxisDbContext db) : IGovernedEntityStateResolver where TEntity : PublicEntity
{
    public string ResourceType => typeof(TEntity).Name;

    public async Task<IReadOnlyDictionary<long, Guid>> ResolvePublicIdsAsync(
        IReadOnlyCollection<long> entityIds,
        CancellationToken cancellationToken = default)
    {
        var ids = entityIds.Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0)
            return new Dictionary<long, Guid>();

        return await db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters()
            .Where(entity => ids.Contains(entity.Id))
            .ToDictionaryAsync(entity => entity.Id, entity => entity.PublicId, cancellationToken);
    }

    public async Task<IReadOnlyList<GovernedEntityStateDto>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        var entities = await db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters().Where(x => ids.Contains(x.PublicId))
            .Select(x => new { x.Id, x.PublicId, x.IsDeleted }).ToArrayAsync(ct);
        var pending = await GovernancePolicyCreationState.PendingIdsAsync(db, ResourceType, entities.Select(x => x.Id).ToArray(), ct);
        var states = await GovernedOperationSummaryQuery.LatestStatesByEntityAsync<TEntity>(db, ResourceType, ids, ct);
        var statesById = states.ToDictionary(state => state.EntityId);
        return entities.Select(entity => (statesById.GetValueOrDefault(entity.PublicId)
            ?? new GovernedEntityStateDto(entity.PublicId, entity.IsDeleted, [])) with
            { CreationPending = pending.Contains(entity.Id) }).ToArray();
    }

    public async Task<GovernedEntityStateDto> GetAsync(Guid id, CancellationToken ct = default)
        => (await GetManyAsync([id], ct)).SingleOrDefault() ?? new(id, false, []);
}
