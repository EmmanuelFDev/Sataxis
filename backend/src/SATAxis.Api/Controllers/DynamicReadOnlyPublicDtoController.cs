using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using SATAxis.Api.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Common;

namespace SATAxis.Api.Controllers;

public abstract class DynamicReadOnlyPublicDtoController<TEntity, TResponse, TQueryDto>
    : ReadOnlyPublicDtoController<TEntity, TResponse>
    where TEntity : PublicEntity
{
    private readonly IDynamicEntityQueryService<TEntity> _dynamicQueries;

    protected DynamicReadOnlyPublicDtoController(
        ICrudService<TEntity> crud,
        IDynamicEntityQueryService<TEntity> dynamicQueries
    ) : base(crud)
    {
        _dynamicQueries = dynamicQueries;
    }

    [HttpPost("search")]
    [SATAxis.Api.Middleware.CancellableQuery]
    [DynamicEntityQueryModelStateFilter]
    public async Task<ActionResult<JsonElement>> Search(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] EntityGetManyDto? request,
        CancellationToken cancellationToken = default
    )
    {
        return Ok(await DynamicEntityQueryExecution.SearchAsync<TEntity, TQueryDto>(_dynamicQueries, request, cancellationToken));
    }

    [HttpPost("{id}")]
    [SATAxis.Api.Middleware.CancellableQuery]
    [DynamicEntityQueryModelStateFilter]
    public async Task<ActionResult<JsonElement>> GetDynamicById(
        string id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] EntityGetSingleDto? request,
        CancellationToken cancellationToken = default
    )
    {
        return Ok(await DynamicEntityQueryExecution.GetByIdAsync<TEntity, TQueryDto>(_dynamicQueries, id, request, cancellationToken));
    }
}
