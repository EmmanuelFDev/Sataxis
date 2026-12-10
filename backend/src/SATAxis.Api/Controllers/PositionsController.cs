using SATAxis.Api.Middleware;
using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SATAxis.Application.Positions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Batch;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[Route("api/positions")]
[ResourcePermission(PositionPermissions.Read)]
public sealed class PositionsController : DynamicCrudController<Position, PositionDynamicQueryDto>
{
    private readonly SATAxis.Application.Positions.IPositionAccessModelService _accessModel;
    private readonly SATAxis.Application.Positions.IPositionLaborRoleModelService _laborRoleModel;
    private readonly IFormalOrganizationLifecycleService _lifecycle;
    private readonly IRelationshipPublicBoundaryService _boundary;
    private readonly JsonSerializerOptions _jsonOptions;

    public PositionsController(
        ICrudService<Position> crud,
        IDynamicEntityQueryService<Position> dynamicQueries,
        SATAxis.Application.Positions.IPositionAccessModelService accessModel,
        SATAxis.Application.Positions.IPositionLaborRoleModelService laborRoleModel,
        IFormalOrganizationLifecycleService lifecycle,
        IRelationshipPublicBoundaryService boundary,
        IOptions<JsonOptions>? jsonOptions = null
    ) : base(crud, dynamicQueries)
    {
        _accessModel = accessModel;
        _laborRoleModel = laborRoleModel;
        _lifecycle = lifecycle;
        _boundary = boundary;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
    }

    [HttpGet]
    public override async Task<ActionResult<PagedResult<Position>>> List(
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
        var result = await Crud.ListAsync(
            new PagedRequest(page, pageSize, search, sortBy, sortDir, filters),
            cancellationToken);
        var items = await _boundary.ToResponsesAsync(result.Items, cancellationToken);
        return Ok(new PagedResult<PositionResponse>(items, result.Total, result.Page, result.PageSize));
    }

    [HttpGet("{id}")]
    public override async Task<ActionResult<Position>> Get(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var entity = await Crud.GetByPublicIdAsync(id, cancellationToken);
        return entity is null ? NotFound() : Ok(await _boundary.ToResponseAsync(entity, cancellationToken));
    }

    [NonAction]
    public override Task<ActionResult<Position>> Create(Position entity, CancellationToken cancellationToken)
        => throw new NotSupportedException("El alta requiere el contrato público de Posición.");

    [HttpPost]
    [ResourcePermission(PositionPermissions.Create)]
    public async Task<ActionResult<PositionResponse>> CreatePosition(
        [FromBody] SavePositionLaborRoleModelRequest request,
        CancellationToken cancellationToken)
    {
        var requested = await _laborRoleModel.SaveAsync(
            null,
            request with { LaborRoleIds = [], RowVersion = null, Reason = request.Reason ?? "Alta de Posición Laboral" },
            cancellationToken);
        var created = await Crud.GetByPublicIdAsync(requested.Id, cancellationToken)
            ?? throw new InvalidOperationException("La propuesta de la Posición Laboral se registró, pero no pudo recuperarse.");
        return CreatedAtAction(
            nameof(Get),
            new { id = created.PublicId },
            await _boundary.ToResponseAsync(created, cancellationToken));
    }

    [NonAction]
    public override Task<ActionResult<Position>> Update(Guid id, Position entity, CancellationToken cancellationToken)
        => throw new NotSupportedException("La edición requiere el contrato PUT de Posición.");

    [HttpPut("{id}")]
    [HttpPost("{id}/update")]
    [ResourcePermission(PositionPermissions.UpdateAttributes, PositionPermissions.Activate, PositionPermissions.Deactivate)]
    public async Task<ActionResult<Position>> Replace(Guid id, [FromBody] PutPositionRequest request, CancellationToken cancellationToken)
    {
        var current = await _laborRoleModel.GetAsync(id, cancellationToken);
        if (current is null) return NotFound();
        try
        {
            Validator.ValidateObject(request, new ValidationContext(request), true);
            await _laborRoleModel.SaveAsync(id, request.ToSaveRequest(current.LaborRoles.Select(role => role.Id).ToArray()), cancellationToken);
            var updated = await Crud.GetByPublicIdAsync(id, cancellationToken);
            return Ok(await _boundary.ToResponseAsync(updated!, cancellationToken));
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (ValidationException exception) { return BadRequest(new { error = exception.Message }); }
    }

    [HttpPatch("{id}")]
    [ResourcePermission(PositionPermissions.UpdateAttributes, PositionPermissions.Activate, PositionPermissions.Deactivate)]
    public async Task<ActionResult<Position>> Patch(Guid id, [FromBody] PatchRequest<PutPositionRequest> request, CancellationToken cancellationToken)
    {
        var current = await _laborRoleModel.GetAsync(id, cancellationToken);
        if (current is null) return NotFound();
        try
        {
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), Convert.FromBase64String(current.RowVersion));
            return await Replace(id, PartialUpdateContract<PutPositionRequest>.Apply(PutPositionRequest.From(current), request, _jsonOptions), cancellationToken);
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (Exception exception) when (exception is ValidationException or JsonException)
        { return BadRequest(new { error = "El cambio contiene un valor no admitido por el contrato de actualización." }); }
    }

    [HttpDelete("{id}")]
    [ResourcePermission(PositionPermissions.Delete)]
    public override async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _lifecycle.DeletePositionAsync(id, cancellationToken, reason);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [NonAction]
    public override Task<ActionResult<Position>> UpdateViaPost(Guid id, Position entity, CancellationToken cancellationToken)
        => throw new NotSupportedException("La edición requiere el contrato PUT de Posición.");

    [ResourcePermission(PositionPermissions.Delete)]
    public override Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return Delete(id, cancellationToken);
    }

    [HttpPost("laborrolemodel/approval-preview")]
    [HttpPost("{id}/laborrolemodel/approval-preview")]
    [ResourcePermission(PositionPermissions.Create, PositionPermissions.UpdateAttributes, PositionPermissions.Activate,
        PositionPermissions.Deactivate, PositionPermissions.AddLaborRole, PositionPermissions.RemoveLaborRole)]
    [CancellableQuery]
    public async Task<ActionResult<ApprovalPreviewDto>> PreviewApproval(
        [FromRoute] Guid? id, [FromBody] SavePositionLaborRoleModelRequest request,
        [FromServices] ICurrentSysUserService requester, CancellationToken cancellationToken)
    {
        if (requester.SysUserPublicId is not { } requesterId) return Forbid();
        try
        {
            return Ok(await _laborRoleModel.PreviewApprovalsAsync(id, request, requesterId, cancellationToken));
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (InvalidOperationException exception) { return BadRequest(new { error = exception.Message }); }
    }

    [HttpGet("{id}/laborrolemodel")]
    public async Task<ActionResult<SATAxis.Application.Positions.PositionLaborRoleModelReadModel>> LaborRoleModel(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var model = await _laborRoleModel.GetAsync(id, cancellationToken);
        return model is null ? NotFound(new { error = "No se encontró la posición laboral." }) : Ok(model);
    }

    [HttpPost("laborrolemodel")]
    [ResourcePermission(PositionPermissions.Create)]
    public async Task<ActionResult<SATAxis.Application.Positions.PositionLaborRoleModelReadModel>> CreateLaborRoleModel(
        [FromBody] SATAxis.Application.Positions.SavePositionLaborRoleModelRequest request,
        CancellationToken cancellationToken
    )
    {
        try { return Ok(await _laborRoleModel.SaveAsync(null, request, cancellationToken)); }
        catch (ValidationException exception) { return BadRequest(new { error = exception.Message }); }
    }

    [HttpPut("{id}/laborrolemodel")]
    [ResourcePermission(PositionPermissions.UpdateAttributes, PositionPermissions.Activate, PositionPermissions.Deactivate,
        PositionPermissions.AddLaborRole, PositionPermissions.RemoveLaborRole, PositionPermissions.Create)]
    public async Task<ActionResult<PositionLaborRoleModelReadModel>> UpdateLaborRoleModel(Guid id, [FromBody] PutPositionLaborRoleModelRequest request, CancellationToken cancellationToken)
    {
        if (await _laborRoleModel.GetAsync(id, cancellationToken) is null) return NotFound();
        try
        {
            Validator.ValidateObject(request, new ValidationContext(request), true);
            return Ok(await _laborRoleModel.SaveAsync(id, request.ToSaveRequest(), cancellationToken));
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (ValidationException exception) { return BadRequest(new { error = exception.Message }); }
    }

    [HttpPatch("{id}/laborrolemodel")]
    [ResourcePermission(PositionPermissions.UpdateAttributes, PositionPermissions.Activate, PositionPermissions.Deactivate,
        PositionPermissions.AddLaborRole, PositionPermissions.RemoveLaborRole, PositionPermissions.Create)]
    public async Task<ActionResult<PositionLaborRoleModelReadModel>> PatchModel(Guid id, [FromBody] PatchRequest<PutPositionLaborRoleModelRequest> request, CancellationToken cancellationToken)
    {
        var current = await _laborRoleModel.GetAsync(id, cancellationToken);
        if (current is null) return NotFound();
        try
        {
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), Convert.FromBase64String(current.RowVersion));
            return await UpdateLaborRoleModel(id, PartialUpdateContract<PutPositionLaborRoleModelRequest>.Apply(PutPositionLaborRoleModelRequest.From(current), request, _jsonOptions), cancellationToken);
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (Exception exception) when (exception is ValidationException or JsonException)
        { return BadRequest(new { error = "El cambio contiene un valor no admitido por el contrato de actualización." }); }
    }

    [HttpGet("{id}/accessmodel")]
    public async Task<ActionResult<object>> AccessModel(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var model = await _accessModel.GetAsync(id, cancellationToken);
        if (model is null)
        {
            return NotFound(new { error = "No se encontró la posición laboral." });
        }

        return Ok(new
        {
            position = model.Position,
            roleRequirements = model.RoleRequirements,
            permissionRequirements = model.DirectPermissions,
            directPermissions = model.DirectPermissions,
            inheritedPermissions = model.InheritedPermissions,
            technicalRolePermissions = model.TechnicalRolePermissions,
            counts = new
            {
                roles = model.Counts.Roles,
                roleRequirements = model.Counts.Roles,
                directPermissions = model.Counts.DirectPermissions,
                inheritedPermissions = model.Counts.InheritedPermissions,
                permissions = model.Counts.TotalPermissions,
                expectedPermissions = model.Counts.TotalPermissions,
                totalPermissions = model.Counts.TotalPermissions
            }
        });
    }
}
