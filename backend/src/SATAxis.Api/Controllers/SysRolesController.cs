using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using SATAxis.Application.Auth;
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
[Route("api/sysroles")]
[ResourcePermission(SysRolePermissions.Read)]
public sealed class SysRolesController : DynamicEntityQueryController<SysRole, SysRoleDynamicQueryDto>
{
    private readonly ISysSecurityCatalogService _catalog;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly GovernedOperationsRealtimeNotifier? _realtime;

    public SysRolesController(
        ISysSecurityCatalogService catalog,
        ICrudService<SysRole> crud,
        IDynamicEntityQueryService<SysRole> dynamicQueries,
        IOptions<JsonOptions>? jsonOptions = null,
        GovernedOperationsRealtimeNotifier? realtime = null
    ) : base(crud, dynamicQueries)
    {
        _catalog = catalog;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
        _realtime = realtime;
    }

    [HttpGet("resource-permissions")]
    public IReadOnlyList<ResourcePermissionDefinition> ResourcePermissions() => ResourcePermissionCatalog.RoleEditorOptions;

    [HttpGet]
    public async Task<ActionResult<PagedResult<SysRoleResponse>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        bool? isActive = Request.Query.TryGetValue("filter.isActive", out var raw) && bool.TryParse(raw.ToString(), out var parsed) ? parsed : null;
        var result = await _catalog.SearchRolesAsync(new SecurityCatalogSearchRequest(page, pageSize, search, sortBy, sortDir, isActive), cancellationToken);
        return result.Status == OperationStatus.Success ? Ok(result.Value) : BadRequest(new { error = result.Error });
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<SysRoleResponse>> Get(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        if (id == Guid.Empty)
        {
            return BadRequest(new { error = "El identificador público del Rol de acceso del Sistema no puede estar vacío." });
        }
        return (await _catalog.GetRoleAsync(id, cancellationToken)) is { } role ? Ok(role) : NotFound();
    }

    [HttpPost]
    [ResourcePermission(SysRolePermissions.Create)]
    public async Task<ActionResult<SysRoleResponse>> Create(
        [FromBody] SaveSysRoleRequest incoming,
        CancellationToken cancellationToken
    )
    {
        var result = await _catalog.CreateRoleAsync(incoming, cancellationToken);
        if (result.Status == OperationStatus.Success && _realtime is not null)
            await _realtime.PublishListCompositionAsync(ModelActionExecutionPolicies.SysRoleEntityType, result.Value!.Id, cancellationToken);
        return result.Status == OperationStatus.Success
            ? CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value)
            : BadRequest(new { error = result.Error });
    }

    [HttpPut("{id}")]
    [ResourcePermission(SysRolePermissions.UpdateAttributes, SysRolePermissions.Activate, SysRolePermissions.Deactivate, SysRolePermissions.UpdateSystemPermissions, SysUserPermissions.UpdateSystemAssignments, SysGroupPermissions.UpdateSystemRoles)]
    public async Task<ActionResult<SysRoleResponse>> Update(
        Guid id,
        [FromBody] PutSysRoleRequest incoming,
        CancellationToken cancellationToken
    )
    {
        if (id == Guid.Empty)
        {
            return BadRequest(new { error = "El identificador público del Rol de acceso del Sistema no puede estar vacío." });
        }
        var result = await _catalog.UpdateRoleAsync(id, incoming, cancellationToken);
        if (result.Status == OperationStatus.Success && _realtime is not null)
            await _realtime.PublishRowChangedAsync(ModelActionExecutionPolicies.SysRoleEntityType, id, cancellationToken);
        return this.ToOkOrErrorActionResult(result);
    }

    [HttpPatch("{id}")]
    [ResourcePermission(SysRolePermissions.UpdateAttributes, SysRolePermissions.Activate, SysRolePermissions.Deactivate, SysRolePermissions.UpdateSystemPermissions, SysUserPermissions.UpdateSystemAssignments, SysGroupPermissions.UpdateSystemRoles)]
    public async Task<ActionResult<SysRoleResponse>> Patch(
        Guid id, [FromBody] PatchRequest<PutSysRoleRequest> request, CancellationToken cancellationToken)
    {
        if (id == Guid.Empty) return BadRequest(new { error = "El identificador público no es válido." });
        var current = await _catalog.GetRoleAsync(id, cancellationToken);
        if (current is null) return NotFound();
        if (!request.RowVersion.AsSpan().SequenceEqual(current.RowVersion))
            return Conflict(new { error = "El registro cambió. Recargue los datos antes de guardar." });
        PutSysRoleRequest incoming;
        try
        {
            incoming = PartialUpdateContract<PutSysRoleRequest>.Apply(PutSysRoleRequest.From(current), request, _jsonOptions);
            foreach (var (selection, version) in new[] { ("sysUserIds", "sysUserCollectionVersion"), ("sysGroupIds", "sysGroupCollectionVersion") })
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
    [ResourcePermission(SysRolePermissions.Delete)]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        if (id == Guid.Empty)
        {
            return BadRequest(new { error = "El identificador público del Rol de acceso del Sistema no puede estar vacío." });
        }
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var result = await _catalog.DeleteRoleAsync(id, cancellationToken, reason);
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
            await _realtime.PublishListCompositionAsync(ModelActionExecutionPolicies.SysRoleEntityType, id, cancellationToken);
        }
    }
}
