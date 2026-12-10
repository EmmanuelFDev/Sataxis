using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Batch;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Api.Services;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/sysgroups")]
[ResourcePermission(SysGroupPermissions.Read)]
public sealed class SysGroupsController : DynamicEntityQueryController<SysGroup, SysGroupDynamicQueryDto>
{
    private readonly ISysSecurityCatalogService _catalog;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly GovernedOperationsRealtimeNotifier? _realtime;

    public SysGroupsController(
        ISysSecurityCatalogService catalog,
        ICrudService<SysGroup> crud,
        IDynamicEntityQueryService<SysGroup> dynamicQueries,
        IOptions<JsonOptions>? jsonOptions = null,
        GovernedOperationsRealtimeNotifier? realtime = null
    ) : base(crud, dynamicQueries)
    {
        _catalog = catalog;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
        _realtime = realtime;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<SysGroupResponse>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        bool? isActive = Request.Query.TryGetValue("filter.isActive", out var raw) && bool.TryParse(raw.ToString(), out var parsed) ? parsed : null;
        var groupSource = Request.Query["filter.groupSource"].ToString();
        if (groupSource.Length > 0 && groupSource is not ("Internal" or "ActiveDirectory"))
            return BadRequest("El origen del grupo no es válido.");
        return Ok(await _catalog.SearchGroupsAsync(new SecurityCatalogSearchRequest(page, pageSize, search, sortBy, sortDir, isActive,
            GroupSource: groupSource.Length == 0 ? null : groupSource), cancellationToken));
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<SysGroupResponse>> Get(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        if (id == Guid.Empty)
        {
            return BadRequest(new { error = "El PublicId del Grupo de acceso del Sistema no es válido." });
        }
        return (await _catalog.GetGroupAsync(id, cancellationToken)) is { } group ? Ok(group) : NotFound();
    }

    [HttpPost]
    [ResourcePermission(SysGroupPermissions.Create)]
    public async Task<ActionResult<SysGroupResponse>> Create(
        [FromBody] SaveSysGroupRequest incoming,
        CancellationToken cancellationToken
    )
    {
        var result = await _catalog.CreateGroupAsync(incoming, cancellationToken);
        if (result.Status == OperationStatus.Success && _realtime is not null)
            await _realtime.PublishListCompositionAsync(ModelActionExecutionPolicies.SysGroupEntityType, result.Value!.Id, cancellationToken);
        return result.Status switch
        {
            OperationStatus.Success => CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value),
            OperationStatus.ValidationError => BadRequest(new { error = result.Error }),
            _ => StatusCode(StatusCodes.Status500InternalServerError)
        };
    }

    [HttpPut("{id}")]
    [ResourcePermission(SysGroupPermissions.UpdateAttributes, SysGroupPermissions.Activate, SysGroupPermissions.Deactivate, SysGroupPermissions.UpdateSystemRoles, SysUserPermissions.UpdateSystemAssignments)]
    public async Task<ActionResult<SysGroupResponse>> Update(
        Guid id,
        [FromBody] PutSysGroupRequest incoming,
        CancellationToken cancellationToken
    )
    {
        if (id == Guid.Empty)
        {
            return BadRequest(new { error = "El PublicId del Grupo de acceso del Sistema no es válido." });
        }

        var result = await _catalog.UpdateGroupAsync(
            id,
            incoming,
            cancellationToken
        );

        if (result.Status == OperationStatus.Success && _realtime is not null)
            await _realtime.PublishRowChangedAsync(ModelActionExecutionPolicies.SysGroupEntityType, id, cancellationToken);
        return this.ToOkOrErrorActionResult(result);
    }

    [HttpPatch("{id}")]
    [ResourcePermission(SysGroupPermissions.UpdateAttributes, SysGroupPermissions.Activate, SysGroupPermissions.Deactivate, SysGroupPermissions.UpdateSystemRoles, SysUserPermissions.UpdateSystemAssignments)]
    public async Task<ActionResult<SysGroupResponse>> Patch(
        Guid id, [FromBody] PatchRequest<PutSysGroupRequest> request, CancellationToken cancellationToken)
    {
        if (id == Guid.Empty) return BadRequest(new { error = "El identificador público no es válido." });
        var current = await _catalog.GetGroupAsync(id, cancellationToken);
        if (current is null) return NotFound();
        if (!request.RowVersion.AsSpan().SequenceEqual(current.RowVersion))
            return Conflict(new { error = "El registro cambió. Recargue los datos antes de guardar." });
        PutSysGroupRequest incoming;
        try
        {
            incoming = PartialUpdateContract<PutSysGroupRequest>.Apply(PutSysGroupRequest.From(current), request, _jsonOptions);
            foreach (var (selection, version) in new[] { ("sysRoleIds", "sysRoleCollectionVersion"), ("sysUserIds", "sysUserCollectionVersion") })
                if (request.RequestedProperties.Contains(selection) && !request.RequestedProperties.Contains(version))
                    return BadRequest(new { error = "Debe indicar la versión original de la colección para modificar sus asignaciones." });
        }
        catch (Exception exception) when (exception is JsonException or ValidationException)
        {
            return BadRequest(new { error = "El cambio contiene un valor no admitido por el contrato de actualización." });
        }
        return await Update(id, incoming, cancellationToken);
    }

    [HttpDelete("{id}")]
    [ResourcePermission(SysGroupPermissions.Delete)]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        if (id == Guid.Empty)
        {
            return BadRequest(new { error = "El PublicId del Grupo de acceso del Sistema no es válido." });
        }
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var result = await _catalog.DeleteGroupAsync(id, cancellationToken, reason);
            await PublishIfSuccessfulAsync(result, id, cancellationToken);
            return StatusCode((int)result.Status, result.Value);
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    private async Task PublishIfSuccessfulAsync(UseCaseResponse response, Guid id, CancellationToken cancellationToken)
    {
        if ((int)response.Status < StatusCodes.Status400BadRequest && _realtime is not null)
        {
            await _realtime.PublishListCompositionAsync(ModelActionExecutionPolicies.SysGroupEntityType, id, cancellationToken);
        }
    }

    [HttpGet("{id}/sysroles")]
    public async Task<ActionResult<SysGroupRolesResponse>> GetSysRoles(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        if (id == Guid.Empty)
        {
            return BadRequest(new { error = "El PublicId del Grupo de acceso del Sistema no es válido." });
        }
        var result = await _catalog.GetGroupRolesAsync(id, cancellationToken);
        return result.Status == OperationStatus.Success ? Ok(result.Value) : NotFound();
    }

    [HttpPost("{id}/sysroles/sync")]
    [ResourcePermission(SysGroupPermissions.UpdateSystemRoles)]
    public async Task<ActionResult<SysGroupRolesResponse>> SyncSysRoles(
        Guid id,
        [FromBody] SyncSysGroupRolesRequest request,
        CancellationToken cancellationToken
    )
    {
        if (id == Guid.Empty)
        {
            return BadRequest(new { error = "El PublicId del Grupo de acceso del Sistema no es válido." });
        }

        var result = await _catalog.SyncGroupRolesAsync(
            id,
            request.SysRoleIds,
            request.CollectionVersion,
            cancellationToken,
            request.OperationReason
        );

        if (result.Status == OperationStatus.Success && _realtime is not null)
            await _realtime.PublishRowChangedAsync(ModelActionExecutionPolicies.SysGroupEntityType, id, cancellationToken);
        return this.ToOkOrErrorActionResult(result);
    }
}
