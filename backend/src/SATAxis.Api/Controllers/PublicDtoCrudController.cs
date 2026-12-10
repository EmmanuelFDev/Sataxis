using Microsoft.AspNetCore.Authorization;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Authorize(Roles = SysRoleCodes.ReadRoles)]
public abstract class PublicDtoCrudController<TEntity, TResponse, TRequest> : ControllerBase
    where TEntity : PublicEntity
{
    protected readonly ICrudService<TEntity> Crud;

    protected PublicDtoCrudController(
        ICrudService<TEntity> crud
    )
    {
        Crud = crud;
    }

    protected abstract Task<OperationResult<TEntity>> ResolveAsync(
        TRequest request,
        CancellationToken cancellationToken
    );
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
        var result = await Crud.ListAsync(new PagedRequest(page, pageSize, search, sortBy, sortDir), cancellationToken);
        var items = await ToResponsesAsync(result.Items, cancellationToken);
        return Ok(new PagedResult<TResponse>(items, result.Total, result.Page, result.PageSize));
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

    [HttpPost]
    [Authorize(Roles = SysRoleCodes.AdminRoles)]
    public virtual async Task<ActionResult<TResponse>> Create(
        [FromBody] TRequest request,
        CancellationToken cancellationToken
    )
    {
        var resolved = await ResolveAsync(request, cancellationToken);
        if (resolved.Status != OperationStatus.Success)
        {
            return ResolutionError(resolved);
        }
        var entity = await Crud.CreateAsync(resolved.Value!, cancellationToken);
        var response = await ToResponseAsync(entity, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = entity.PublicId }, response);
    }

    [HttpPut("{id}")]
    [Authorize(Roles = SysRoleCodes.AdminRoles)]
    public virtual async Task<ActionResult<TResponse>> Update(
        Guid id,
        [FromBody] TRequest request,
        CancellationToken cancellationToken
    )
    {
        var current = await Crud.GetByPublicIdAsync(id, cancellationToken);
        if (current is null)
        {
            return NotFound();
        }
        var resolved = await ResolveAsync(request, cancellationToken);
        if (resolved.Status != OperationStatus.Success)
        {
            return ResolutionError(resolved);
        }
        var entity = await Crud.UpdateByInternalIdAsync(current.Id, resolved.Value!, cancellationToken);
        return entity is null ? NotFound() : Ok(await ToResponseAsync(entity, cancellationToken));
    }

    [HttpPost("{id}/update")]
    [Authorize(Roles = SysRoleCodes.AdminRoles)]
    public virtual Task<ActionResult<TResponse>> UpdateViaPost(
        Guid id,
        [FromBody] TRequest request,
        CancellationToken cancellationToken
    )
    {
        return Update(id, request, cancellationToken);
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

    // Sólo los catálogos que publican acciones PUT/PATCH tipadas usan este flujo.
    // No agrega endpoints ni habilita edición en los demás controladores derivados.
    protected async Task<ActionResult<TResponse>> ReplaceCatalogAsync<TPut>(
        Guid id, TPut request, Func<TPut, TRequest> toRequest, CancellationToken cancellationToken,
        Func<TResponse, TPut> fromResponse, JsonSerializerOptions jsonOptions, ICatalogUpdateExecution updateExecution)
        where TPut : PutRequest
    {
        try { Validator.ValidateObject(request, new ValidationContext(request), validateAllProperties: true); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
        // Las referencias y los bloqueos de negocio deben seguir siendo válidos hasta el commit.
        // El DTO, la resolución y las reglas siguen siendo propios de cada entidad.
        return await updateExecution.ExecuteAsync<ActionResult<TResponse>>(async ct =>
        {
            var current = await Crud.GetByPublicIdAsync(id, ct);
            if (current is null) return NotFound();
            if (!current.RowVersion.AsSpan().SequenceEqual(request.RowVersion))
                return Conflict(new { error = "El recurso cambió desde su lectura. Recargue los datos antes de guardar." });
            var resolved = await ResolveAsync(toRequest(request), ct);
            if (resolved.Status != OperationStatus.Success) return ResolutionError(resolved);
            var entity = resolved.Value!;
            entity.RowVersion = request.RowVersion.ToArray();
            var validation = await ValidateCatalogUpdateAsync(entity, current, ct);
            if (validation is not null) return StatusCode((int)validation.Status, validation.Value);
            var intent = PartialUpdateContract<TPut>.Describe(
                fromResponse(await ToResponseAsync(current, ct)),
                fromResponse(await ToResponseAsync(entity, ct)), jsonOptions, request.RequestedProperties);
            var updated = await Crud.UpdateByInternalIdAsync(current.Id, entity, ct, intent);
            return updated is null ? NotFound() : Ok(await ToResponseAsync(updated, ct));
        }, cancellationToken);
    }

    protected async Task<ActionResult<TResponse>> PatchCatalogAsync<TPut>(
        Guid id, PatchRequest<TPut> request, Func<TResponse, TPut> fromResponse,
        Func<TPut, TRequest> toRequest, JsonSerializerOptions jsonOptions, CancellationToken cancellationToken, ICatalogUpdateExecution updateExecution)
        where TPut : PutRequest
    {
        var current = await Crud.GetByPublicIdAsync(id, cancellationToken);
        if (current is null) return NotFound();
        if (!current.RowVersion.AsSpan().SequenceEqual(request.RowVersion))
            return Conflict(new { error = "El recurso cambió desde su lectura. Recargue los datos antes de guardar." });
        TPut replacement;
        try
        {
            replacement = PartialUpdateContract<TPut>.Apply(
                fromResponse(await ToResponseAsync(current, cancellationToken)), request, jsonOptions);
        }
        catch (JsonException) { return BadRequest(new { error = "Los valores del cambio no coinciden con el contrato del catálogo." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
        return await ReplaceCatalogAsync(id, replacement, toRequest, cancellationToken, fromResponse, jsonOptions, updateExecution);
    }

    protected virtual Task<UseCaseResponse?> ValidateCatalogUpdateAsync(
        TEntity entity, TEntity current, CancellationToken cancellationToken)
        => Task.FromResult<UseCaseResponse?>(null);

    protected ActionResult ResolutionError(
        OperationResult<TEntity> result
    )
    {
        return result.Status switch
        {
            OperationStatus.NotFound => NotFound(new { error = result.Error }),
            OperationStatus.ValidationError => BadRequest(new { error = result.Error }),
            OperationStatus.Conflict => Conflict(new { error = result.Error }),
            _ => StatusCode(StatusCodes.Status500InternalServerError)
        };
    }
}
