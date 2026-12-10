using SATAxis.Api.Security;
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
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[Route("api/positionlaborroles")]
[ResourcePermission(PositionPermissions.Read)]
public sealed class PositionLaborRolesController : DynamicPublicDtoCrudController<PositionLaborRole, PositionLaborRoleResponse, SavePositionLaborRoleRequest, PositionLaborRoleDynamicQueryDto>
{
    private readonly IFormalOrganizationRelationshipLifecycleService _lifecycle;
    private readonly IRelationshipPublicBoundaryService _boundary;
    private readonly JsonSerializerOptions _jsonOptions;
    public PositionLaborRolesController(
        ICrudService<PositionLaborRole> service,
        IDynamicEntityQueryService<PositionLaborRole> dynamicQueries,
        IFormalOrganizationRelationshipLifecycleService lifecycle,
        IRelationshipPublicBoundaryService boundary,
        IOptions<JsonOptions>? jsonOptions = null
    ) : base(service, dynamicQueries)
    {
        _lifecycle = lifecycle;
        _boundary = boundary;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
    }

    [HttpPost]
    [ResourcePermission(PositionPermissions.AddLaborRole)]
    public override async Task<ActionResult<PositionLaborRoleResponse>> Create(
        [FromBody] SavePositionLaborRoleRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            Validator.ValidateObject(request, new ValidationContext(request), true);
            var response = await _lifecycle.SavePositionLaborRoleAsync(null, request, cancellationToken);
            if (response.Status == UseCaseHttpStatus.Created && response.Value is PositionLaborRoleResponse created)
                return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [NonAction]
    public override Task<ActionResult<PositionLaborRoleResponse>> Update(
        Guid id,
        [FromBody] SavePositionLaborRoleRequest request,
        CancellationToken cancellationToken
    )
    {
        throw new NotSupportedException("La edición del vínculo requiere su contrato PUT específico.");
    }

    [NonAction]
    public override Task<ActionResult<PositionLaborRoleResponse>> UpdateViaPost(
        Guid id,
        SavePositionLaborRoleRequest request,
        CancellationToken cancellationToken
    )
    {
        return Update(id, request, cancellationToken);
    }

    [HttpPut("{id}")]
    [HttpPost("{id}/update")]
    [ResourcePermission(PositionPermissions.AddLaborRole, PositionPermissions.RemoveLaborRole)]
    public async Task<ActionResult<PositionLaborRoleResponse>> Replace(Guid id, [FromBody] PutPositionLaborRoleRequest request, CancellationToken cancellationToken)
    {
        try
        {
            Validator.ValidateObject(request, new ValidationContext(request), true);
            var response = await _lifecycle.SavePositionLaborRoleAsync(id, request.ToSaveRequest(), cancellationToken);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (ValidationException exception) { return BadRequest(new { error = exception.Message }); }
    }

    [HttpPatch("{id}")]
    [ResourcePermission(PositionPermissions.AddLaborRole, PositionPermissions.RemoveLaborRole)]
    public async Task<ActionResult<PositionLaborRoleResponse>> Patch(Guid id, [FromBody] PatchRequest<PutPositionLaborRoleRequest> request, CancellationToken cancellationToken)
    {
        var current = await Crud.GetByPublicIdAsync(id, cancellationToken);
        if (current is null) return NotFound();
        try
        {
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), current.RowVersion);
            var before = PutPositionLaborRoleRequest.From(await _boundary.ToResponseAsync(current, cancellationToken));
            return await Replace(id, PartialUpdateContract<PutPositionLaborRoleRequest>.Apply(before, request, _jsonOptions), cancellationToken);
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (Exception exception) when (exception is ValidationException or JsonException)
        { return BadRequest(new { error = "El cambio contiene un valor no admitido por el contrato de actualización." }); }
    }

    [HttpDelete("{id}")]
    [ResourcePermission(PositionPermissions.RemoveLaborRole)]
    public override async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var before = await Crud.GetByPublicIdAsync(id, cancellationToken);
        if (before is null)
        {
            return NotFound();
        }
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _lifecycle.DeletePositionLaborRoleByInternalIdAsync(before.Id, cancellationToken, reason);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [ResourcePermission(PositionPermissions.RemoveLaborRole)]
    public override Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return Delete(id, cancellationToken);
    }

    protected override Task<OperationResult<PositionLaborRole>> ResolveAsync(
        SavePositionLaborRoleRequest request,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ResolveAsync(request, cancellationToken);
    }
    protected override Task<PositionLaborRoleResponse> ToResponseAsync(
        PositionLaborRole entity,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponseAsync(entity, cancellationToken);
    }
    protected override Task<IReadOnlyList<PositionLaborRoleResponse>> ToResponsesAsync(
        IReadOnlyCollection<PositionLaborRole> entities,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponsesAsync(entities, cancellationToken);
    }
}
