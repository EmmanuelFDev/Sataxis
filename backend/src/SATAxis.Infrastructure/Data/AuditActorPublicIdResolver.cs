using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Data;

internal static class AuditActorPublicIdResolver
{
    internal static async Task<IReadOnlyDictionary<long, Guid>> ResolveAsync(
        SataxisDbContext dbContext,
        IEnumerable<BaseEntity> entities,
        CancellationToken cancellationToken
    )
    {
        return await ResolveAsync(
            dbContext,
            entities.SelectMany(entity => new[]
            {
                entity.CreatedBySysUserId,
                entity.UpdatedBySysUserId,
                entity.DeletedBySysUserId
            }),
            cancellationToken);
    }

    internal static async Task<IReadOnlyDictionary<long, Guid>> ResolveAsync(
        SataxisDbContext dbContext,
        IEnumerable<long?> actorIds,
        CancellationToken cancellationToken
    )
    {
        var internalIds = actorIds
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToArray();

        if (internalIds.Length == 0)
        {
            return new Dictionary<long, Guid>();
        }

        return await dbContext.SysUsers
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(user => internalIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.PublicId, cancellationToken);
    }

    internal static async Task<IReadOnlyDictionary<long, Guid>> ResolveAsync(
        IApplicationDataSession dataSession,
        IEnumerable<BaseEntity> entities,
        CancellationToken cancellationToken
    )
    {
        return await ResolveAsync(
            dataSession,
            entities.SelectMany(entity => new[]
            {
                entity.CreatedBySysUserId,
                entity.UpdatedBySysUserId,
                entity.DeletedBySysUserId
            }),
            cancellationToken);
    }

    internal static async Task<IReadOnlyDictionary<long, Guid>> ResolveAsync(
        IApplicationDataSession dataSession,
        IEnumerable<long?> actorIds,
        CancellationToken cancellationToken
    )
    {
        var internalIds = actorIds
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToArray();

        if (internalIds.Length == 0)
        {
            return new Dictionary<long, Guid>();
        }

        return await dataSession.QueryAll<SysUser>()
            .AsNoTracking()
            .Where(user => internalIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.PublicId, cancellationToken);
    }

    internal static Guid? PublicId(
        long? internalId,
        IReadOnlyDictionary<long, Guid> publicIds
    )
    {
        return internalId.HasValue && publicIds.TryGetValue(internalId.Value, out var publicId)
            ? publicId
            : null;
    }
}
