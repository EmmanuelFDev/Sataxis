using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Common;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Persistence;

public sealed class EfApplicationDataSession : IApplicationDataSession
{
    private readonly SataxisDbContext _db;

    internal SataxisDbContext Context => _db;

    public EfApplicationDataSession(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    public IQueryable<TEntity> Query<TEntity>() where TEntity : BaseEntity
    {
        return _db.Set<TEntity>();
    }
    public IQueryable<TEntity> QueryAll<TEntity>() where TEntity : class
    {
        return _db.Set<TEntity>().IgnoreQueryFilters();
    }

    public void Add<TEntity>(
        TEntity entity
    )
        where TEntity : BaseEntity
    {
        _db.Set<TEntity>().Add(entity);
    }
    public async ValueTask AddAsync<TEntity>(
        TEntity entity,
        CancellationToken cancellationToken = default
    )
        where TEntity : BaseEntity

    {
        _ = await _db.Set<TEntity>().AddAsync(entity, cancellationToken);
    }
    public void AddRange<TEntity>(
        IEnumerable<TEntity> entities
    )
        where TEntity : BaseEntity
    {
        _db.Set<TEntity>().AddRange(entities);
    }
    public Task AddRangeAsync<TEntity>(
        IEnumerable<TEntity> entities,
        CancellationToken cancellationToken = default
    )
        where TEntity : BaseEntity

    {
        return _db.Set<TEntity>().AddRangeAsync(entities, cancellationToken);
    }

    public void Update<TEntity>(
        TEntity entity
    )
        where TEntity : BaseEntity
    {
        _db.Set<TEntity>().Update(entity);
    }
    public void UpdateRange<TEntity>(
        IEnumerable<TEntity> entities
    )
        where TEntity : BaseEntity
    {
        _db.Set<TEntity>().UpdateRange(entities);
    }
    public void Remove<TEntity>(
        TEntity entity
    )
        where TEntity : BaseEntity
    {
        _db.Set<TEntity>().Remove(entity);
    }
    public void RemoveRange<TEntity>(
        IEnumerable<TEntity> entities
    )
        where TEntity : BaseEntity
    {
        _db.Set<TEntity>().RemoveRange(entities);
    }
    public Task<int> HardDeleteAsync<TEntity>(
        IReadOnlyCollection<long> ids,
        CancellationToken cancellationToken = default
    )
        where TEntity : class

    {
        return _db.HardDeleteAsync<TEntity>(ids, cancellationToken);
    }

    public Task<int> SaveChangesAsync(
        CancellationToken cancellationToken = default
    )
    {
        return _db.SaveChangesAsync(cancellationToken);
    }
    public Task<bool> CanConnectAsync(
        CancellationToken cancellationToken = default
    )
    {
        return _db.Database.CanConnectAsync(cancellationToken);
    }

    public Task<TResult> ExecuteTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default,
        System.Data.IsolationLevel isolationLevel = System.Data.IsolationLevel.ReadCommitted
    )
    {
        return SataxisEfTransaction.ExecuteAsync(
            _db,
            async ct =>
            {
                var result = await operation(ct);
                await _db.SaveChangesAsync(ct);
                return result;
            },
            cancellationToken,
            isolationLevel);
    }
}
