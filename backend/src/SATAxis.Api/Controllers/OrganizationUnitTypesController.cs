using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Batch;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[Route("api/organizationunittypes")]
[ResourcePermission(OrganizationUnitTypePermissions.Read)]
public sealed class OrganizationUnitTypesController : DynamicPublicDtoCrudController<OrganizationUnitType, OrganizationUnitTypeResponse, SaveOrganizationUnitTypeRequest, OrganizationUnitTypeDynamicQueryDto>
{
    private readonly IFormalOrganizationLifecycleService _lifecycle;
    private readonly IRelationshipPublicBoundaryService _boundary;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly IOrganizationUnitTypeModelService _model;

    public OrganizationUnitTypesController(
        ICrudService<OrganizationUnitType> crud,
        IDynamicEntityQueryService<OrganizationUnitType> dynamicQueries,
        IFormalOrganizationLifecycleService lifecycle,
        IRelationshipPublicBoundaryService boundary,
        IOrganizationUnitTypeModelService model,
        IOptions<JsonOptions>? jsonOptions = null
    ) : base(crud, dynamicQueries)
    {
        _lifecycle = lifecycle;
        _boundary = boundary;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
        _model = model;
    }

    [HttpPost]
    [ResourcePermission(OrganizationUnitTypePermissions.Create)]
    public override async Task<ActionResult<OrganizationUnitTypeResponse>> Create([FromBody] SaveOrganizationUnitTypeRequest request, CancellationToken cancellationToken)
    {
        var response = await _model.CreateAsync(request, cancellationToken);
        return StatusCode((int)response.Status, response.Value);
    }

    [NonAction]
    public override Task<ActionResult<OrganizationUnitTypeResponse>> Update(Guid id, SaveOrganizationUnitTypeRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException("La edición requiere el contrato PUT específico del catálogo.");

    [NonAction]
    public override Task<ActionResult<OrganizationUnitTypeResponse>> UpdateViaPost(Guid id, SaveOrganizationUnitTypeRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException("La edición requiere el contrato PUT específico del catálogo.");

    [HttpPut("{id}")]
    [ResourcePermission(OrganizationUnitTypePermissions.UpdateAttributes, OrganizationUnitTypePermissions.Activate,
        OrganizationUnitTypePermissions.Deactivate, OrganizationUnitTypePermissions.Create)]
    public async Task<ActionResult<OrganizationUnitTypeResponse>> Replace(Guid id, [FromBody] PutOrganizationUnitTypeRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var response = await _model.SaveAsync(id, request, cancellationToken);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (ResourceVersionConflictException exception)
        {
            return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception));
        }
    }

    [HttpPost("{id}/update")]
    [ResourcePermission(OrganizationUnitTypePermissions.UpdateAttributes, OrganizationUnitTypePermissions.Activate,
        OrganizationUnitTypePermissions.Deactivate, OrganizationUnitTypePermissions.Create)]
    public Task<ActionResult<OrganizationUnitTypeResponse>> ReplaceViaPost(Guid id, [FromBody] PutOrganizationUnitTypeRequest request, CancellationToken cancellationToken)
        => Replace(id, request, cancellationToken);

    [HttpPatch("{id}")]
    [ResourcePermission(OrganizationUnitTypePermissions.UpdateAttributes, OrganizationUnitTypePermissions.Activate,
        OrganizationUnitTypePermissions.Deactivate, OrganizationUnitTypePermissions.Create)]
    public async Task<ActionResult<OrganizationUnitTypeResponse>> Patch(Guid id, [FromBody] PatchRequest<PutOrganizationUnitTypeRequest> request, CancellationToken cancellationToken)
    {
        var current = await Crud.GetByPublicIdAsync(id, cancellationToken);
        if (current is null) return NotFound();
        if (!current.RowVersion.SequenceEqual(request.RowVersion))
            return Conflict(new { error = "El Tipo de Unidad Organizativa cambió desde su lectura. Recargue los datos antes de guardar." });
        try
        {
            var original = PutOrganizationUnitTypeRequest.From(await _boundary.ToResponseAsync(current, cancellationToken));
            return await Replace(id, PartialUpdateContract<PutOrganizationUnitTypeRequest>.Apply(original, request, _jsonOptions), cancellationToken);
        }
        catch (JsonException)
        {
            return BadRequest(new { error = "Los valores no coinciden con el contrato del Tipo de Unidad Organizativa." });
        }
        catch (ValidationException exception)
        {
            return BadRequest(new { error = exception.Message });
        }
    }

    protected override Task<OperationResult<OrganizationUnitType>> ResolveAsync(
        SaveOrganizationUnitTypeRequest request,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ResolveAsync(request, cancellationToken);
    }

    protected override Task<OrganizationUnitTypeResponse> ToResponseAsync(
        OrganizationUnitType entity,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponseAsync(entity, cancellationToken);
    }

    protected override Task<IReadOnlyList<OrganizationUnitTypeResponse>> ToResponsesAsync(
        IReadOnlyCollection<OrganizationUnitType> entities,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponsesAsync(entities, cancellationToken);
    }

    [HttpDelete("{id}")]
    [ResourcePermission(OrganizationUnitTypePermissions.Delete)]
    public override async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _lifecycle.DeleteOrganizationUnitTypeAsync(id, cancellationToken, reason);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [ResourcePermission(OrganizationUnitTypePermissions.Delete)]
    public override Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return Delete(id, cancellationToken);
    }

}
