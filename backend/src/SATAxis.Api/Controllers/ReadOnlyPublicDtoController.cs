using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Authorize(Roles = SysRoleCodes.ReadRoles)]
public abstract class ReadOnlyPublicDtoController<TEntity, TResponse> : ControllerBase
    where TEntity : PublicEntity
{
    protected readonly ICrudService<TEntity> Crud;

    protected ReadOnlyPublicDtoController(
        ICrudService<TEntity> crud
    )
    {
        Crud = crud;
    }

    protected abstract Task<TResponse> ToResponseAsync(
        TEntity entity,
        CancellationToken cancellationToken
    );
    protected abstract Task<IReadOnlyList<TResponse>> ToResponsesAsync(
        IReadOnlyCollection<TEntity> entities,
        CancellationToken cancellationToken
    );

    [HttpGet]
    public virtual async Task<ActionResult<PagedResult<TResponse>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        var filters = Request.Query
            .Where(x => x.Key.StartsWith("filter.", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(
                x => x.Key["filter.".Length..],
                x => x.Value.ToString(),
                StringComparer.OrdinalIgnoreCase);
        var result = await Crud.ListAsync(new PagedRequest(page, pageSize, search, sortBy, sortDir, filters), cancellationToken);
        var responses = await ToResponsesAsync(result.Items, cancellationToken);
        return Ok(new PagedResult<TResponse>(responses, result.Total, result.Page, result.PageSize));
    }

    [HttpGet("{id}")]
    public virtual async Task<ActionResult<TResponse>> Get(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var entity = await Crud.GetByPublicIdAsync(id, cancellationToken);
        return entity is null ? NotFound() : Ok(await ToResponseAsync(entity, cancellationToken));
    }
}
