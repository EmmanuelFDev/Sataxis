using Microsoft.AspNetCore.Authorization;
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

using SATAxis.Api.Security;
using SATAxis.Application.Auth;
namespace SATAxis.Api.Controllers;

[Route("api/laborroles")]
[ResourcePermission(LaborRolePermissions.Read)]
public sealed class LaborRolesController : DynamicReadOnlyPublicDtoController<LaborRole, LaborRoleResponse, LaborRoleDynamicQueryDto>
{
    private readonly SATAxis.Application.LaborRoles.ILaborRoleModelService _model;
    private readonly IFormalOrganizationLifecycleService _lifecycle;
    private readonly IRelationshipPublicBoundaryService _boundary;
    private readonly JsonSerializerOptions _jsonOptions;

    public LaborRolesController(
        ICrudService<LaborRole> crud,
        IDynamicEntityQueryService<LaborRole> dynamicQueries,
        SATAxis.Application.LaborRoles.ILaborRoleModelService model,
        IFormalOrganizationLifecycleService lifecycle,
        IRelationshipPublicBoundaryService boundary,
        IOptions<JsonOptions>? jsonOptions = null
    ) : base(crud, dynamicQueries)
    {
        _model = model;
        _lifecycle = lifecycle;
        _boundary = boundary;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
    }

    protected override Task<LaborRoleResponse> ToResponseAsync(
        LaborRole entity,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponseAsync(entity, cancellationToken);
    }

    protected override Task<IReadOnlyList<LaborRoleResponse>> ToResponsesAsync(
        IReadOnlyCollection<LaborRole> entities,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponsesAsync(entities, cancellationToken);
    }

    [HttpDelete("{id}")]
    [ResourcePermission(LaborRolePermissions.Delete)]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _lifecycle.DeleteLaborRoleAsync(id, cancellationToken, reason);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("{id}/delete")]
    [ResourcePermission(LaborRolePermissions.Delete)]
    public Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return Delete(id, cancellationToken);
    }

    [HttpGet("{id}/model")]
    public async Task<ActionResult<SATAxis.Application.LaborRoles.LaborRoleModelReadModel>> Model(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var model = await _model.GetAsync(id, cancellationToken);
        return model is null ? NotFound(new { error = "No se encontró el rol laboral." }) : Ok(model);
    }

    [HttpPost("model")]
    [ResourcePermission(LaborRolePermissions.Create)]
    public async Task<ActionResult<SATAxis.Application.LaborRoles.LaborRoleModelReadModel>> CreateModel(
        [FromBody] SATAxis.Application.LaborRoles.SaveLaborRoleModelRequest request,
        CancellationToken cancellationToken
    )
    {
        return Ok(await _model.SaveAsync(null, request, cancellationToken));
    }

    [HttpPut("{id}/model")]
    [ResourcePermission(LaborRolePermissions.Create, LaborRolePermissions.UpdateAttributes, LaborRolePermissions.Activate, LaborRolePermissions.Deactivate, LaborRolePermissions.ChangeTechnicalComposition)]
    public async Task<ActionResult<LaborRoleModelReadModel>> UpdateModel(Guid id, [FromBody] PutLaborRoleModelRequest request, CancellationToken cancellationToken)
    {
        if (await _model.GetAsync(id, cancellationToken) is null) return NotFound();
        try
        {
            Validator.ValidateObject(request, new ValidationContext(request), true);
            return Ok(await _model.SaveAsync(id, request.ToSaveRequest(), cancellationToken));
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (ValidationException exception) { return BadRequest(new { error = exception.Message }); }
    }

    [HttpPatch("{id}/model")]
    [ResourcePermission(LaborRolePermissions.Create, LaborRolePermissions.UpdateAttributes, LaborRolePermissions.Activate, LaborRolePermissions.Deactivate, LaborRolePermissions.ChangeTechnicalComposition)]
    public async Task<ActionResult<LaborRoleModelReadModel>> PatchModel(Guid id, [FromBody] PatchRequest<PutLaborRoleModelRequest> request, CancellationToken cancellationToken)
    {
        var current = await _model.GetAsync(id, cancellationToken);
        if (current is null) return NotFound();
        try
        {
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), Convert.FromBase64String(current.RowVersion));
            return await UpdateModel(id, PartialUpdateContract<PutLaborRoleModelRequest>.Apply(PutLaborRoleModelRequest.From(current), request, _jsonOptions), cancellationToken);
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (Exception exception) when (exception is ValidationException or JsonException)
        { return BadRequest(new { error = "El cambio contiene un valor no admitido por el contrato de actualización." }); }
    }

}
