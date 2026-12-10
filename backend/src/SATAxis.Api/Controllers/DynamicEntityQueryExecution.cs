using SATAxis.Application.Abstractions;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Common;

namespace SATAxis.Api.Controllers;

internal static class DynamicEntityQueryExecution
{
    public static async Task<DynamicEntitySearchResult> SearchAsync<TEntity, TQueryDto>(
        IDynamicEntityQueryService<TEntity> dynamicQueries,
        EntityGetManyDto? request,
        CancellationToken cancellationToken,
        Func<IReadOnlyDictionary<string, object?>, IReadOnlyDictionary<string, object?>>? transformRecord = null
    )
        where TEntity : class
    {
        var result = await dynamicQueries.SearchAsync<TQueryDto>(request ?? new EntityGetManyDto(), cancellationToken);
        if (transformRecord is not null)
        {
            result = result with { Records = result.Records.Select(transformRecord).ToList() };
        }

        return result;
    }

    public static async Task<IReadOnlyDictionary<string, object?>> GetByIdAsync<TEntity, TQueryDto>(
        IDynamicEntityQueryService<TEntity> dynamicQueries,
        string id,
        EntityGetSingleDto? request,
        CancellationToken cancellationToken,
        Func<IReadOnlyDictionary<string, object?>, IReadOnlyDictionary<string, object?>>? transformRecord = null
    )
        where TEntity : PublicEntity
    {
        var record = await dynamicQueries.GetByIdAsync<TQueryDto>(id, request ?? new EntityGetSingleDto(), cancellationToken);
        if (transformRecord is not null)
        {
            record = transformRecord(record);
        }

        return record;
    }
}
