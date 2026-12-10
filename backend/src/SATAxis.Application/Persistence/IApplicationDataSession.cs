using SATAxis.Domain.Common;

namespace SATAxis.Application.Persistence;

/// <summary>
/// Puerta única de persistencia transaccional utilizada por los casos de uso.
/// Las capas de presentación y procesos batch dependen de este contrato; la
/// implementación concreta (EF Core/SQL Server) pertenece exclusivamente a
/// Infrastructure.
/// </summary>
public interface IApplicationDataSession
{
    IQueryable<TEntity> Query<TEntity>() where TEntity : BaseEntity;
    IQueryable<TEntity> QueryAll<TEntity>() where TEntity : class;

    void Add<TEntity>(
        TEntity entity
    ) where TEntity : BaseEntity;
    ValueTask AddAsync<TEntity>(
        TEntity entity,
        CancellationToken cancellationToken = default
    ) where TEntity : BaseEntity;
    void AddRange<TEntity>(
        IEnumerable<TEntity> entities
    ) where TEntity : BaseEntity;
    Task AddRangeAsync<TEntity>(
        IEnumerable<TEntity> entities,
        CancellationToken cancellationToken = default
    ) where TEntity : BaseEntity;

    void Update<TEntity>(
        TEntity entity
    ) where TEntity : BaseEntity;
    void UpdateRange<TEntity>(
        IEnumerable<TEntity> entities
    ) where TEntity : BaseEntity;
    void Remove<TEntity>(
        TEntity entity
    ) where TEntity : BaseEntity;
    void RemoveRange<TEntity>(
        IEnumerable<TEntity> entities
    ) where TEntity : BaseEntity;
    Task<int> HardDeleteAsync<TEntity>(
        IReadOnlyCollection<long> ids,
        CancellationToken cancellationToken = default
    ) where TEntity : class;

    Task<int> SaveChangesAsync(
        CancellationToken cancellationToken = default
    );
    Task<bool> CanConnectAsync(
        CancellationToken cancellationToken = default
    );
    Task<TResult> ExecuteTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default,
        System.Data.IsolationLevel isolationLevel = System.Data.IsolationLevel.ReadCommitted
    );
}
