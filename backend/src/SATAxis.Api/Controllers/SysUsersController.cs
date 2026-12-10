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
[Route("api/sysusers")]
[ResourcePermission(SysUserPermissions.Read)]
public sealed class SysUsersController : DynamicEntityQueryController<SysUser, SysUserDynamicQueryDto>
{
    private readonly ISysUserSecurityAssignmentService _security;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly GovernedOperationsRealtimeNotifier? _realtime;

    public SysUsersController(
        ISysUserSecurityAssignmentService security,
        ICrudService<SysUser> crud,
        IDynamicEntityQueryService<SysUser> dynamicQueries,
        IOptions<JsonOptions>? jsonOptions = null,
        GovernedOperationsRealtimeNotifier? realtime = null
    ) : base(crud, dynamicQueries)
    {
        _security = security;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
        _realtime = realtime;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<SysUserResponse>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        [FromQuery(Name = "filter.sysRoleIds")] string? sysRoleIds = null,
        CancellationToken cancellationToken = default
    )
    {
        bool? isActive = Request.Query.TryGetValue("filter.isActive", out var raw) && bool.TryParse(raw.ToString(), out var parsed) ? parsed : null;
        var roleIds = (sysRoleIds ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(value => Guid.TryParse(value, out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToArray();
        return Ok(await _security.SearchSysUsersAsync(
            new SecurityCatalogSearchRequest(page, pageSize, search, sortBy, sortDir, isActive, roleIds),
            cancellationToken));
    }

    [HttpGet("password-policy")]
    public ActionResult<SystemPasswordPolicyResponse> PasswordPolicy()
        => Ok(SystemPasswordPolicy.Current);

    [HttpGet("{id}/approval-impact")]
    public async Task<IActionResult> ApprovalImpact(Guid id, CancellationToken cancellationToken)
    {
        var response = await _security.ReadApprovalImpactAsync(id, cancellationToken);
        return StatusCode((int)response.Status, response.Value);
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<SysUserResponse>> Get(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        if (id == Guid.Empty)
        {
            return BadRequest(new { error = "El PublicId del Usuario del Sistema no es válido." });
        }
        return (await _security.GetSysUserAsync(id, cancellationToken)) is { } user ? Ok(user) : NotFound();
    }

    [HttpPost]
    [ResourcePermission(SysUserPermissions.Create)]
    public async Task<ActionResult<SysUserResponse>> Create(
        [FromBody] SaveSysUserRequest incoming,
        CancellationToken cancellationToken
    )
    {
        var result = await _security.CreateSysUserAsync(incoming, cancellationToken);
        if (result.Status == OperationStatus.Success && _realtime is not null)
            await _realtime.PublishListCompositionAsync(ModelActionExecutionPolicies.SysUserEntityType, result.Value!.Id, cancellationToken);
        return result.Status switch
        {
            OperationStatus.Success => CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value),
            OperationStatus.ValidationError => BadRequest(new { error = result.Error }),
            _ => StatusCode(StatusCodes.Status500InternalServerError)
        };
    }

    [HttpPut("{id}")]
    [ResourcePermission(SysUserPermissions.UpdateAttributes, SysUserPermissions.Activate, SysUserPermissions.Deactivate, SysUserPermissions.UpdateSystemAssignments, SysUserPermissions.UpdateAuthentication)]
    public async Task<ActionResult<SysUserResponse>> Update(
        Guid id,
        [FromBody] PutSysUserRequest incoming,
        CancellationToken cancellationToken
    )
    {
        if (id == Guid.Empty)
        {
            return BadRequest(new { error = "El PublicId del Usuario del Sistema no es válido." });
        }

        var result = await _security.UpdateSysUserAsync(
            id,
            incoming,
            cancellationToken
        );

        if (result.Status == OperationStatus.Success && _realtime is not null)
            await _realtime.PublishRowChangedAsync(ModelActionExecutionPolicies.SysUserEntityType, id, cancellationToken);
        return this.ToOkOrErrorActionResult(result);
    }

    [HttpPatch("{id}")]
    [ResourcePermission(SysUserPermissions.UpdateAttributes, SysUserPermissions.Activate, SysUserPermissions.Deactivate, SysUserPermissions.UpdateSystemAssignments, SysUserPermissions.UpdateAuthentication)]
    public async Task<ActionResult<SysUserResponse>> Patch(
        Guid id, [FromBody] PatchRequest<PutSysUserRequest> request, CancellationToken cancellationToken)
    {
        if (id == Guid.Empty) return BadRequest(new { error = "El identificador público no es válido." });
        var current = await _security.GetSysUserAsync(id, cancellationToken);
        if (current is null) return NotFound();
        if (!request.RowVersion.AsSpan().SequenceEqual(current.RowVersion))
            return Conflict(new { error = "El registro cambió. Recargue los datos antes de guardar." });
        PutSysUserRequest incoming;
        try
        {
            incoming = PartialUpdateContract<PutSysUserRequest>.Apply(PutSysUserRequest.From(current), request, _jsonOptions);
            foreach (var pair in new[] { (Selection: "sysGroupIds", Version: "sysGroupCollectionVersion"), (Selection: "sysRoleIds", Version: "sysRoleCollectionVersion") })
                if (incoming.RequestedProperties?.Contains(pair.Selection, StringComparer.OrdinalIgnoreCase) == true
                    && incoming.RequestedProperties.Contains(pair.Version, StringComparer.OrdinalIgnoreCase) != true)
                    return BadRequest(new { error = "Debe indicar la versión original de la colección para modificar sus asignaciones." });
        }
        catch (Exception exception) when (exception is JsonException or ValidationException)
        {
            return BadRequest(new { error = "El cambio contiene un valor no admitido por el contrato de actualización." });
        }
        return await Update(id, incoming, cancellationToken);
    }

    [HttpPut("{id}/authentication")]
    [ResourcePermission(SysUserPermissions.UpdateAuthentication)]
    public async Task<ActionResult<SysUserResponse>> UpdateAuthentication(
        Guid id, [FromBody] PutSysUserAuthenticationRequest request, CancellationToken cancellationToken)
    {
        if (id == Guid.Empty) return BadRequest(new { error = "El identificador público no es válido." });
        var result = await _security.UpdateSysUserAuthenticationAsync(id, request, cancellationToken);
        if (result.Status == OperationStatus.Success && _realtime is not null)
            await _realtime.PublishRowChangedAsync(ModelActionExecutionPolicies.SysUserEntityType, id, cancellationToken);
        return this.ToOkOrErrorActionResult(result);
    }

    [HttpDelete("{id}")]
    [ResourcePermission(SysUserPermissions.Delete)]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        if (id == Guid.Empty)
        {
            return BadRequest(new { error = "El PublicId del Usuario del Sistema no es válido." });
        }
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var result = await _security.DeleteSysUserAsync(id, cancellationToken, reason);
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
            await _realtime.PublishListCompositionAsync(ModelActionExecutionPolicies.SysUserEntityType, id, cancellationToken);
        }
    }

    [HttpGet("{id}/sysgroups")]
    public async Task<ActionResult<SysUserGroupsResponse>> GetSysGroups(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        if (id == Guid.Empty)
        {
            return BadRequest(new { error = "El PublicId del Usuario del Sistema no es válido." });
        }
        var result = await _security.GetSysGroupsAsync(id, cancellationToken);
        return result.Status == OperationStatus.Success ? Ok(result.Value) : NotFound();
    }

    [HttpPost("{id}/sysgroups/sync")]
    [ResourcePermission(SysUserPermissions.UpdateSystemAssignments)]
    public async Task<ActionResult<SysUserGroupsResponse>> SyncSysGroups(
        Guid id,
        [FromBody] SyncSysUserGroupsRequest request,
        CancellationToken cancellationToken
    )
    {
        if (id == Guid.Empty)
        {
            return BadRequest(new { error = "El PublicId del Usuario del Sistema no es válido." });
        }

        var result = await _security.SyncSysGroupsAsync(
            id,
            request.SysGroupIds,
            request.CollectionVersion,
            cancellationToken,
            request.OperationReason
        );

        if (result.Status == OperationStatus.Success && _realtime is not null)
            await _realtime.PublishRowChangedAsync(ModelActionExecutionPolicies.SysUserEntityType, id, cancellationToken);
        return this.ToOkOrErrorActionResult(result);
    }

    [HttpGet("{id}/sysroles")]
    public async Task<ActionResult<SysUserRolesResponse>> GetSysRoles(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        if (id == Guid.Empty)
        {
            return BadRequest(new { error = "El PublicId del Usuario del Sistema no es válido." });
        }
        var result = await _security.GetSysRolesAsync(id, cancellationToken);
        return result.Status == OperationStatus.Success ? Ok(result.Value) : NotFound();
    }

    [HttpPost("{id}/sysroles/sync")]
    [ResourcePermission(SysUserPermissions.UpdateSystemAssignments)]
    public async Task<ActionResult<SysUserRolesResponse>> SyncSysRoles(
        Guid id,
        [FromBody] SyncSysUserRolesRequest request,
        CancellationToken cancellationToken
    )
    {
        if (id == Guid.Empty)
        {
            return BadRequest(new { error = "El PublicId del Usuario del Sistema no es válido." });
        }

        var result = await _security.SyncSysRolesAsync(
            id,
            request.SysRoleIds,
            request.CollectionVersion,
            cancellationToken,
            request.OperationReason
        );

        if (result.Status == OperationStatus.Success && _realtime is not null)
            await _realtime.PublishRowChangedAsync(ModelActionExecutionPolicies.SysUserEntityType, id, cancellationToken);
        return this.ToOkOrErrorActionResult(result);
    }
}
