using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using SATAxis.Api.Diagnostics;
using SATAxis.Application.DynamicQueries;

namespace SATAxis.Api.Controllers;

public abstract class DynamicSearchController<TEntity, TQueryDto> : ControllerBase
    where TEntity : class
{
    private readonly IDynamicEntityQueryService<TEntity> _dynamicQueries;

    protected DynamicSearchController(
        IDynamicEntityQueryService<TEntity> dynamicQueries
    )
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
        return Ok(await DynamicEntityQueryExecution.SearchAsync<TEntity, TQueryDto>(
               _dynamicQueries,
               request,
               cancellationToken));
    }
}
