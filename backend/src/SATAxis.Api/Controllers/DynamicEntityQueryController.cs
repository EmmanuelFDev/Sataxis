using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using SATAxis.Api.Diagnostics;
using SATAxis.Api.Serialization;
using SATAxis.Application.Abstractions;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Common;

namespace SATAxis.Api.Controllers;

public abstract class DynamicEntityQueryController<TEntity, TQueryDto> : ControllerBase
    where TEntity : PublicEntity
{
    protected readonly ICrudService<TEntity> Crud;
    protected readonly IDynamicEntityQueryService<TEntity> DynamicQueries;

    protected DynamicEntityQueryController(
        ICrudService<TEntity> crud,
        IDynamicEntityQueryService<TEntity> dynamicQueries
    )
    {
        Crud = crud;
        DynamicQueries = dynamicQueries;
    }

    [HttpPost("search")]
    [SATAxis.Api.Middleware.CancellableQuery]
    [DynamicEntityQueryModelStateFilter]
    public async Task<ActionResult<JsonElement>> Search(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] EntityGetManyDto? request,
        CancellationToken cancellationToken = default
    )
    {
        return Ok(await DynamicEntityQueryExecution.SearchAsync<TEntity, TQueryDto>(DynamicQueries, request, cancellationToken));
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
        return Ok(await DynamicEntityQueryExecution.GetByIdAsync<TEntity, TQueryDto>(DynamicQueries, id, request, cancellationToken));
    }
}
