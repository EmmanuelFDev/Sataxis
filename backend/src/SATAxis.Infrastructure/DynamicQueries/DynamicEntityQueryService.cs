using SATAxis.Infrastructure.Operations;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Common;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.DynamicQueries;

public sealed class DynamicEntityQueryService<TEntity> : IDynamicEntityQueryService<TEntity>
    where TEntity : class
{
    private readonly SataxisDbContext _db;
    private readonly DynamicEntityQueryOptions _options;
    private readonly IReadOnlyList<IDynamicEntityReadScope<TEntity>> _scopes;

    public DynamicEntityQueryService(
        SataxisDbContext db,
        DynamicEntityQueryOptions options,
        IEnumerable<IDynamicEntityReadScope<TEntity>> scopes
    )
    {
        _db = db;
        _options = options;
        _scopes = scopes.ToList();
    }

    public Task<DynamicEntitySearchResult> SearchAsync(
        EntityGetManyDto request,
        CancellationToken cancellationToken = default
    )
    {
        return CreateExecutor().SearchAsync(request, cancellationToken);
    }

    public Task<DynamicEntitySearchResult> SearchAsync<TQueryDto>(
        EntityGetManyDto request,
        CancellationToken cancellationToken = default
    )
    {
        return CreateExecutor(typeof(TQueryDto)).SearchAsync(request, cancellationToken);
    }

    public Task<IReadOnlyDictionary<string, object?>> GetByIdAsync(
        string id,
        EntityGetSingleDto request,
        CancellationToken cancellationToken = default
    )
    {
        return GetByIdCoreAsync(id, request, typeof(TEntity), cancellationToken);
    }

    public Task<IReadOnlyDictionary<string, object?>> GetByIdAsync<TQueryDto>(
        string id,
        EntityGetSingleDto request,
        CancellationToken cancellationToken = default
    )
    {
        return GetByIdCoreAsync(id, request, typeof(TQueryDto), cancellationToken);
    }

    private Task<IReadOnlyDictionary<string, object?>> GetByIdCoreAsync(
        string id,
        EntityGetSingleDto request,
        Type contractType,
        CancellationToken cancellationToken
    )
    {
        if (!typeof(PublicEntity).IsAssignableFrom(typeof(TEntity)))
        {
            throw DynamicEntityQueryException.BadRequest(
                "ENTITY_KEY_NOT_SUPPORTED",
                $"La entidad {typeof(TEntity).Name} no posee un identificador público consultable.",
                "id");
        }

        return CreateExecutor(contractType).GetByIdAsync(id, request, cancellationToken);
    }

    private DynamicEntityQueryExecutor<TEntity> CreateExecutor(
        Type? contractType = null
    )
    {
        return new(
            _db,
            _options,
            contractType,
            ApplyScopes);
    }

    private IQueryable<TEntity> ApplyScopes(
        IQueryable<TEntity> query
    )
    {
        query = AvailableProductQueries.Apply(query);
        foreach (var scope in _scopes)
        {
            query = scope.Apply(query);
        }

        return query;
    }
}
