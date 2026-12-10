namespace SATAxis.Application.DynamicQueries;

public interface IDynamicEntityQueryService<TEntity> where TEntity : class
{
    Task<DynamicEntitySearchResult> SearchAsync<TQueryDto>(
        EntityGetManyDto request,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyDictionary<string, object?>> GetByIdAsync<TQueryDto>(
        string id,
        EntityGetSingleDto request,
        CancellationToken cancellationToken = default
    );
}
