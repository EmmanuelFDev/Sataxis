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

[Route("api/technicalroles")]
[ResourcePermission(TechnicalRolePermissions.Read)]
public sealed class TechnicalRolesController : DynamicPublicDtoCrudController<TechnicalRole, TechnicalRoleResponse, SaveTechnicalRoleRequest, TechnicalRoleDynamicQueryDto>
{
    private readonly ITechnicalAccessModelService _technicalModel;
    private readonly ITechnicalCatalogLifecycleService _lifecycle;
    private readonly IAccessCatalogPublicBoundaryService _boundary;

    public TechnicalRolesController(
        ICrudService<TechnicalRole> crud,
        IDynamicEntityQueryService<TechnicalRole> dynamicQueries,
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
    [ResourcePermission(TechnicalRolePermissions.Create, TechnicalRolePermissions.UpdateAttributes, TechnicalRolePermissions.Activate, TechnicalRolePermissions.Deactivate, TechnicalRolePermissions.ChangeTechnicalComposition, TechnicalRolePermissions.ConfigureOperations)]
    public override async Task<ActionResult<TechnicalRoleResponse>> Create(
        [FromBody] SaveTechnicalRoleRequest request,
        CancellationToken cancellationToken
    )
    {
        TechnicalRoleModelReadModel? before = null;
        var saved = await _technicalModel.SaveTechnicalRoleAsync(null, new SaveTechnicalRoleModelRequest(request.Code, request.Name, request.BusinessApplicationId, request.ConnectorId,
            request.Description, request.Criticality, request.Status, before?.TechnicalPermissions.Select(x => x.Id).ToArray() ?? [],
            RowVersion: before?.RowVersion, Reason: request.Reason, MaterializationMode: request.MaterializationMode, DefaultTargetScope: request.DefaultTargetScope,
            TechnicalAccessResourceId: request.TechnicalAccessResourceId, RoleRelations: before?.RoleRelations, Operations: before?.Operations)
            { AccessMechanismId = request.AccessMechanismId, Action = request.Action, AccessRight = request.AccessRight }, cancellationToken);
        var created = await Crud.GetByPublicIdAsync(saved.Id, cancellationToken)
            ?? throw new InvalidOperationException("No se encontró la ficha pendiente recién creada.");
        return CreatedAtAction(nameof(Get), new { id = saved.Id }, await ToResponseAsync(created, cancellationToken));
    }

    [NonAction]
    public override Task<ActionResult<TechnicalRoleResponse>> Update(Guid id, SaveTechnicalRoleRequest request, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Utilice el contrato de actualización específico de la entidad.");

    [HttpPut("{id}")]
    [HttpPost("{id}/update")]
    [ResourcePermission(TechnicalRolePermissions.Create, TechnicalRolePermissions.UpdateAttributes, TechnicalRolePermissions.Activate, TechnicalRolePermissions.Deactivate, TechnicalRolePermissions.ChangeTechnicalComposition, TechnicalRolePermissions.ConfigureOperations)]
    public async Task<ActionResult<TechnicalRoleResponse>> Put(Guid id, [FromBody] PutTechnicalRoleRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var blocked = await _lifecycle.ValidateTechnicalRoleMutationAsync(id, cancellationToken);
            if (blocked is not null) return StatusCode((int)blocked.Status, blocked.Value);
            if (await _technicalModel.GetTechnicalRoleAsync(id, cancellationToken) is null) return NotFound();
            System.ComponentModel.DataAnnotations.Validator.ValidateObject(request, new(request), true);
            await _technicalModel.SaveTechnicalRoleAsync(id, request.ToSaveRequest(), cancellationToken);
            var current = await Crud.GetByPublicIdAsync(id, cancellationToken);
            return current is null ? NotFound() : Ok(await ToResponseAsync(current, cancellationToken));
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (System.ComponentModel.DataAnnotations.ValidationException) { return BadRequest(new { error = "El campo falta o contiene un valor no admitido por el contrato de actualización." }); }
        catch (System.Text.Json.JsonException) { return BadRequest(new { error = "La configuración contiene un campo no editable o un valor inválido." }); }
    }

    [HttpPatch("{id}")]
    [ResourcePermission(TechnicalRolePermissions.Create, TechnicalRolePermissions.UpdateAttributes, TechnicalRolePermissions.Activate, TechnicalRolePermissions.Deactivate, TechnicalRolePermissions.ChangeTechnicalComposition, TechnicalRolePermissions.ConfigureOperations)]
    public async Task<ActionResult<TechnicalRoleResponse>> Patch(Guid id, [FromBody] PatchRequest<PutTechnicalRoleRequest> request, CancellationToken cancellationToken)
    {
        try
        {
            var current = await _technicalModel.GetTechnicalRoleAsync(id, cancellationToken);
            if (current is null) return NotFound();
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), Convert.FromBase64String(current.RowVersion));
            return await Put(id, PartialUpdateContract<PutTechnicalRoleRequest>.Apply(PutTechnicalRoleRequest.From(current), request,
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)), cancellationToken);
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (System.ComponentModel.DataAnnotations.ValidationException) { return BadRequest(new { error = "El campo falta o contiene un valor no admitido por el contrato de actualización." }); }
        catch (System.Text.Json.JsonException) { return BadRequest(new { error = "La configuración contiene un campo no editable o un valor inválido." }); }
    }

    [HttpDelete("{id}")]
    [ResourcePermission(TechnicalRolePermissions.Create, TechnicalRolePermissions.UpdateAttributes, TechnicalRolePermissions.Activate, TechnicalRolePermissions.Deactivate, TechnicalRolePermissions.ChangeTechnicalComposition, TechnicalRolePermissions.ConfigureOperations)]
    public override async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _lifecycle.DeleteTechnicalRoleAsync(id, cancellationToken, reason);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (System.Text.Json.JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [NonAction]
    public override Task<ActionResult<TechnicalRoleResponse>> UpdateViaPost(
        Guid id,
        SaveTechnicalRoleRequest request,
        CancellationToken cancellationToken
    )
    {
        return Update(id, request, cancellationToken);
    }

    [ResourcePermission(TechnicalRolePermissions.Delete)]
    public override Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return Delete(id, cancellationToken);
    }

    protected override Task<OperationResult<TechnicalRole>> ResolveAsync(
        SaveTechnicalRoleRequest request,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ResolveAsync(request, cancellationToken);
    }

    protected override Task<TechnicalRoleResponse> ToResponseAsync(
        TechnicalRole entity,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponseAsync(entity, cancellationToken);
    }

    protected override Task<IReadOnlyList<TechnicalRoleResponse>> ToResponsesAsync(
        IReadOnlyCollection<TechnicalRole> entities,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponsesAsync(entities, cancellationToken);
    }

}
