using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Authorize(Roles = SysRoleCodes.ReadRoles)]
public abstract class CrudController<TEntity> : ControllerBase where TEntity : PublicEntity
{
    protected readonly ICrudService<TEntity> Crud;

    protected CrudController(
        ICrudService<TEntity> crud
    )
    {
        Crud = crud;
    }

    [HttpGet]
    public virtual async Task<ActionResult<PagedResult<TEntity>>> List(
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
        return Ok(result);
    }

    [HttpGet("{id}")]
    public virtual async Task<ActionResult<TEntity>> Get(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var entity = await Crud.GetByPublicIdAsync(id, cancellationToken);
        return entity is null ? NotFound() : Ok(entity);
    }

    [HttpPost]
    [Authorize(Roles = SysRoleCodes.AdminRoles)]
    public virtual async Task<ActionResult<TEntity>> Create(
        [FromBody] TEntity entity,
        CancellationToken cancellationToken
    )
    {
        var created = await Crud.CreateAsync(entity, cancellationToken);
        return CreatedAtAction(
            nameof(Get),
            new { id = created.PublicId },
            created);
    }

    [HttpPut("{id}")]
    [Authorize(Roles = SysRoleCodes.AdminRoles)]
    public virtual async Task<ActionResult<TEntity>> Update(
        Guid id,
        [FromBody] TEntity entity,
        CancellationToken cancellationToken
    )
    {
        var current = await Crud.GetByPublicIdAsync(id, cancellationToken);
        if (current is null)
        {
            return NotFound();
        }
        var updated = await Crud.UpdateByInternalIdAsync(current.Id, entity, cancellationToken);
        return updated is null ? NotFound() : Ok(updated);
    }

    [HttpPost("{id}/update")]
    [Authorize(Roles = SysRoleCodes.AdminRoles)]
    public virtual Task<ActionResult<TEntity>> UpdateViaPost(
        Guid id,
        [FromBody] TEntity entity,
        CancellationToken cancellationToken
    )
    {
        return Update(id, entity, cancellationToken);
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = SysRoleCodes.AdminRoles)]
    public abstract Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    );

    [HttpPost("{id}/delete")]
    [Authorize(Roles = SysRoleCodes.AdminRoles)]
    public abstract Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    );

}

