using SATAxis.Api.Security;
using SATAxis.Application.Auth;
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

[Route("api/technicalpermissions")]
[ResourcePermission(TechnicalPermissionPermissions.Read)]
public sealed class TechnicalPermissionsController : DynamicPublicDtoCrudController<TechnicalPermission, TechnicalPermissionResponse, SaveTechnicalPermissionRequest, TechnicalPermissionDynamicQueryDto>
{
    private readonly ITechnicalAccessModelService _technicalModel;
    private readonly ITechnicalCatalogLifecycleService _lifecycle;
    private readonly IAccessCatalogPublicBoundaryService _boundary;

    public TechnicalPermissionsController(
        ICrudService<TechnicalPermission> crud,
        IDynamicEntityQueryService<TechnicalPermission> dynamicQueries,
        IAccessChangeTaskApplicationService tasks,
        IAccessImpactPopulationQuery population,
        ITechnicalAccessCatalogService technicalCatalog,
        ITechnicalAccessModelService technicalModel,
        ITechnicalCatalogLifecycleService lifecycle,
        IAccessCatalogPublicBoundaryService boundary
    ) : base(crud, dynamicQueries)
    {
        _technicalModel = technicalModel;
        _lifecycle = lifecycle;
        _boundary = boundary;
    }

    [HttpPost]
    [ResourcePermission(TechnicalPermissionPermissions.Create, TechnicalPermissionPermissions.UpdateAttributes, TechnicalPermissionPermissions.Activate, TechnicalPermissionPermissions.Deactivate, TechnicalPermissionPermissions.ConfigureOperations)]
    public override async Task<ActionResult<TechnicalPermissionResponse>> Create(
        [FromBody] SaveTechnicalPermissionRequest request,
        CancellationToken cancellationToken
    )
    {
        var saved = await _technicalModel.SaveTechnicalPermissionAsync(null, new SaveTechnicalPermissionModelRequest(request.Code, request.Name, request.BusinessApplicationId, request.ConnectorId,
            request.TechnicalAccessResourceId, null, request.Action, request.Description, request.Criticality, request.Status,
            RowVersion: request.RowVersion, Reason: request.Reason, Operations: request.Operations)
            { AccessRight = request.AccessRight, AccessMechanismId = request.AccessMechanismId }, cancellationToken);
        var created = await Crud.GetByPublicIdAsync(saved.Id, cancellationToken)
            ?? throw new InvalidOperationException("No se encontró la ficha pendiente recién creada.");
        return CreatedAtAction(nameof(Get), new { id = saved.Id }, await ToResponseAsync(created, cancellationToken));
    }

    [NonAction]
    public override Task<ActionResult<TechnicalPermissionResponse>> Update(Guid id, SaveTechnicalPermissionRequest request, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Utilice el contrato de actualización específico de la entidad.");

    [HttpPut("{id}")]
    [HttpPost("{id}/update")]
    [ResourcePermission(TechnicalPermissionPermissions.Create, TechnicalPermissionPermissions.UpdateAttributes, TechnicalPermissionPermissions.Activate, TechnicalPermissionPermissions.Deactivate, TechnicalPermissionPermissions.ConfigureOperations)]
    public async Task<ActionResult<TechnicalPermissionResponse>> Put(Guid id, [FromBody] PutTechnicalPermissionRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var blocked = await _lifecycle.ValidateTechnicalPermissionMutationAsync(id, cancellationToken);
            if (blocked is not null) return StatusCode((int)blocked.Status, blocked.Value);
            if (await _technicalModel.GetTechnicalPermissionAsync(id, cancellationToken) is null) return NotFound();
            System.ComponentModel.DataAnnotations.Validator.ValidateObject(request, new(request), true);
            await _technicalModel.SaveTechnicalPermissionAsync(id, request.ToSaveRequest(), cancellationToken);
            var current = await Crud.GetByPublicIdAsync(id, cancellationToken);
            return current is null ? NotFound() : Ok(await ToResponseAsync(current, cancellationToken));
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (System.ComponentModel.DataAnnotations.ValidationException) { return BadRequest(new { error = "El campo falta o contiene un valor no admitido por el contrato de actualización." }); }
        catch (System.Text.Json.JsonException) { return BadRequest(new { error = "La configuración contiene un campo no editable o un valor inválido." }); }
    }

    [HttpPatch("{id}")]
    [ResourcePermission(TechnicalPermissionPermissions.Create, TechnicalPermissionPermissions.UpdateAttributes, TechnicalPermissionPermissions.Activate, TechnicalPermissionPermissions.Deactivate, TechnicalPermissionPermissions.ConfigureOperations)]
    public async Task<ActionResult<TechnicalPermissionResponse>> Patch(Guid id, [FromBody] PatchRequest<PutTechnicalPermissionRequest> request, CancellationToken cancellationToken)
    {
        try
        {
            var current = await _technicalModel.GetTechnicalPermissionAsync(id, cancellationToken);
            if (current is null) return NotFound();
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), Convert.FromBase64String(current.RowVersion));
            return await Put(id, PartialUpdateContract<PutTechnicalPermissionRequest>.Apply(PutTechnicalPermissionRequest.From(current), request,
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)), cancellationToken);
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (System.ComponentModel.DataAnnotations.ValidationException) { return BadRequest(new { error = "El campo falta o contiene un valor no admitido por el contrato de actualización." }); }
        catch (System.Text.Json.JsonException) { return BadRequest(new { error = "La configuración contiene un campo no editable o un valor inválido." }); }
    }

    [HttpDelete("{id}")]
    [ResourcePermission(TechnicalPermissionPermissions.Create, TechnicalPermissionPermissions.UpdateAttributes, TechnicalPermissionPermissions.Activate, TechnicalPermissionPermissions.Deactivate, TechnicalPermissionPermissions.ConfigureOperations)]
    public override async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _lifecycle.DeleteTechnicalPermissionAsync(id, cancellationToken, reason);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (System.Text.Json.JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [NonAction]
    public override Task<ActionResult<TechnicalPermissionResponse>> UpdateViaPost(
        Guid id,
        SaveTechnicalPermissionRequest request,
        CancellationToken cancellationToken
    )
    {
        return Update(id, request, cancellationToken);
    }

    [ResourcePermission(TechnicalPermissionPermissions.Delete)]
    public override Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return Delete(id, cancellationToken);
    }

    protected override Task<OperationResult<TechnicalPermission>> ResolveAsync(
        SaveTechnicalPermissionRequest request,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ResolveAsync(request, cancellationToken);
    }

    protected override Task<TechnicalPermissionResponse> ToResponseAsync(
        TechnicalPermission entity,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponseAsync(entity, cancellationToken);
    }

    protected override Task<IReadOnlyList<TechnicalPermissionResponse>> ToResponsesAsync(
        IReadOnlyCollection<TechnicalPermission> entities,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponsesAsync(entities, cancellationToken);
    }

}
