using SATAxis.Api.Middleware;
﻿using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System.Text.Json;
using System.ComponentModel.DataAnnotations;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

using SATAxis.Api.Security;
namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/organizationtree/admin")]
[ResourcePermission(OrganizationUnitPermissions.Read)]
public sealed class OrganizationTreeAdminController : ControllerBase
{
    private readonly IOrganizationTreeAdministrationService _service;
    private readonly JsonSerializerOptions _jsonOptions;
    public OrganizationTreeAdminController(
        IOrganizationTreeAdministrationService service,
        IOptions<JsonOptions>? jsonOptions = null
    )
    {
        _service = service;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
    }

    [HttpGet("nodes/unit/{id}")]
    public async Task<IActionResult> Item(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var item = await _service.GetItemAsync(id, cancellationToken);
        return item is null ? NotFound() : Ok(item);
    }

    [HttpGet("units/table")]
    public Task<OrganizationUnitTablePage> Table(int page = 1, int pageSize = 50, string? search = null, string? status = null,
        Guid? organizationUnitTypeId = null, Guid? responsiblePersonId = null,
        string? sortBy = null, string? sortDir = null, CancellationToken cancellationToken = default)
        => _service.GetTableAsync(new(page,pageSize,search,sortBy,sortDir,new Dictionary<string,string>
        {
            ["status"] = status ?? "all",
            ["organizationUnitTypeId"] = organizationUnitTypeId?.ToString() ?? "",
            ["responsiblePersonId"] = responsiblePersonId?.ToString() ?? ""
        }),cancellationToken);

    [HttpGet("options/{kind}")]
    public async Task<PagedResult<OrganizationUnitOption>> Options([FromServices] IResourcePermissionEvaluator permissions,
        string kind, int page = 1, int pageSize = 20, string? search = null,
        Guid? currentUnitId = null, Guid? selectedId = null, CancellationToken cancellationToken = default)
    {
        if (kind == "types") await permissions.RequireAsync([OrganizationUnitTypePermissions.Read], cancellationToken);
        return await _service.GetOptionsAsync(kind, page, pageSize, search, currentUnitId, selectedId, cancellationToken);
    }

    [HttpPost("nodes")]
    [ResourcePermission(OrganizationUnitPermissions.Create)]
    public async Task<IActionResult> Create(
        [FromBody] OrganizationTreeNodeCommand request,
        CancellationToken cancellationToken
    )
    {
        try { return ToActionResult(await _service.CreateAsync(request, cancellationToken)); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPut("nodes/{type}/{id}")]
    [ResourcePermission(OrganizationUnitPermissions.Create, OrganizationUnitPermissions.UpdateAttributes, OrganizationUnitPermissions.Move, OrganizationUnitPermissions.Activate, OrganizationUnitPermissions.Deactivate, OrganizationUnitPermissions.AddPosition, OrganizationUnitPermissions.RemovePosition, OrganizationUnitPermissions.AddContextualLaborRole, OrganizationUnitPermissions.RemoveContextualLaborRole)]
    public async Task<IActionResult> Update(
        string type,
        Guid id,
        [FromBody] PutOrganizationUnitRequest request,
        CancellationToken cancellationToken
    )
    {
        try { return ToActionResult(await _service.UpdateAsync(type, id, request.ToCommand(), cancellationToken)); }
        catch (ResourceVersionConflictException error) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, error)); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("nodes/approval-preview")]
    [ResourcePermission(OrganizationUnitPermissions.Create)]
    [CancellableQuery]
    public Task<IActionResult> PreviewCreation([FromBody] OrganizationTreeNodeCommand request,
        [FromServices] ICurrentSysUserService actor, CancellationToken cancellationToken) =>
        ReadApprovalPreviewAsync(null, request, actor, cancellationToken);

    [HttpPost("nodes/unit/{id}/approval-preview")]
    [ResourcePermission(OrganizationUnitPermissions.Create, OrganizationUnitPermissions.UpdateAttributes, OrganizationUnitPermissions.Move, OrganizationUnitPermissions.Activate, OrganizationUnitPermissions.Deactivate, OrganizationUnitPermissions.AddPosition, OrganizationUnitPermissions.RemovePosition, OrganizationUnitPermissions.AddContextualLaborRole, OrganizationUnitPermissions.RemoveContextualLaborRole)]
    [CancellableQuery]
    public async Task<IActionResult> PreviewUpdate(Guid id, [FromBody] PatchRequest<PutOrganizationUnitRequest> request,
        [FromServices] ICurrentSysUserService actor, CancellationToken cancellationToken)
    {
        var current = await _service.GetUpdateAsync(id, cancellationToken);
        if (current is null) return NotFound();
        if (!current.RowVersion.SequenceEqual(request.RowVersion))
            return Conflict(new ApiMessage("La Unidad Organizativa cambió desde su lectura. Recargue los datos antes de guardar."));
        try
        {
            var command = PartialUpdateContract<PutOrganizationUnitRequest>.Apply(current, request, _jsonOptions).ToCommand();
            return await ReadApprovalPreviewAsync(id, command, actor, cancellationToken);
        }
        catch (JsonException) { return BadRequest(new ApiMessage("Los valores del cambio no coinciden con el contrato de Unidad Organizativa.")); }
        catch (ValidationException error) { return BadRequest(new ApiMessage(error.Message)); }
    }

    private async Task<IActionResult> ReadApprovalPreviewAsync(Guid? id, OrganizationTreeNodeCommand request,
        ICurrentSysUserService actor, CancellationToken ct)
    {
        if (actor.SysUserPublicId is not Guid requester) return Forbid();
        try { return ToActionResult(await _service.PreviewApprovalsAsync(id, request, requester, ct)); }
        catch (ResourceVersionConflictException error) { return Conflict(new ApiMessage(error.Message)); }
        catch (ValidationException error) { return BadRequest(new ApiMessage(error.Message)); }
        catch (InvalidOperationException error) { return BadRequest(new ApiMessage(error.Message)); }
    }

    [HttpPatch("nodes/{type}/{id}")]
    [ResourcePermission(OrganizationUnitPermissions.Create, OrganizationUnitPermissions.UpdateAttributes, OrganizationUnitPermissions.Move, OrganizationUnitPermissions.Activate, OrganizationUnitPermissions.Deactivate, OrganizationUnitPermissions.AddPosition, OrganizationUnitPermissions.RemovePosition, OrganizationUnitPermissions.AddContextualLaborRole, OrganizationUnitPermissions.RemoveContextualLaborRole)]
    public async Task<IActionResult> Patch(string type, Guid id, [FromBody] PatchRequest<PutOrganizationUnitRequest> request, CancellationToken cancellationToken)
    {
        var current = await _service.GetUpdateAsync(id, cancellationToken);
        if (current is null) return NotFound();
        if (!current.RowVersion.SequenceEqual(request.RowVersion))
            return Conflict(new { error = "La Unidad Organizativa cambió desde su lectura. Recargue los datos antes de guardar." });
        try
        {
            return await Update(type, id, PartialUpdateContract<PutOrganizationUnitRequest>.Apply(current, request, _jsonOptions), cancellationToken);
        }
        catch (JsonException)
        {
            return BadRequest(new { error = "Los valores del cambio no coinciden con el contrato de Unidad Organizativa." });
        }
        catch (ValidationException exception)
        {
            return BadRequest(new { error = exception.Message });
        }
    }

    [HttpDelete("nodes/{type}/{id}")]
    [ResourcePermission(OrganizationUnitPermissions.Delete)]
    public async Task<IActionResult> Delete(
        string type,
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            return ToActionResult(await _service.DeleteAsync(type, id, cancellationToken, reason));
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    private ObjectResult ToActionResult(
        UseCaseResponse response
    )
    {
        return StatusCode((int)response.Status, response.Value);
    }
}
