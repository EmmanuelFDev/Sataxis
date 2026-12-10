using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using SATAxis.Api.Middleware;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Batch;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[Route("api/applications")]
[ResourcePermission(BusinessApplicationPermissions.Read)]
public sealed class BusinessApplicationsController : DynamicCrudController<BusinessApplication, BusinessApplicationDynamicQueryDto>
{
    private readonly IBusinessApplicationManagementService _management;
    private readonly IExternalAccountResolutionTestService _resolutionTest;
    private readonly ITechnicalCatalogLifecycleService _lifecycle;
    private readonly JsonSerializerOptions _json;

    public BusinessApplicationsController(
        ICrudService<BusinessApplication> crud,
        IDynamicEntityQueryService<BusinessApplication> dynamicQueries,
        IBusinessApplicationManagementService management,
        IExternalAccountResolutionTestService resolutionTest,
        ITechnicalCatalogLifecycleService lifecycle,
        IOptions<JsonOptions>? json = null
    ) : base(crud, dynamicQueries)
    {
        _management = management;
        _resolutionTest = resolutionTest;
        _lifecycle = lifecycle;
        _json = json?.Value.JsonSerializerOptions ?? new(JsonSerializerDefaults.Web);
    }

    [HttpGet]
    public override async Task<ActionResult<PagedResult<BusinessApplication>>> List(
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
        var result = await _management.ListAsync(new PagedRequest(page, pageSize, search, sortBy, sortDir, filters), cancellationToken);
        return Ok(result);
    }

    [HttpGet("governedstates")]
    public async Task<ActionResult<IReadOnlyList<GovernedEntityStateDto>>> GovernedStates(
        CancellationToken cancellationToken = default)
    {
        return Ok(await _management.GetGovernedStatesAsync(cancellationToken));
    }

    [HttpGet("{id}/governedstates")]
    public async Task<ActionResult<BusinessApplicationGovernedDetailStateDto>> GovernedDetailState(
        Guid id,
        [FromQuery] string scope,
        CancellationToken cancellationToken = default)
    {
        if (scope is not ("connectors" or "accessmodel"))
            return BadRequest(new { message = "El alcance gobernado solicitado no es válido." });
        var state = await _management.GetGovernedDetailStateAsync(id, scope, cancellationToken);
        return state is null ? NotFound() : Ok(state);
    }

    [HttpGet("{id}")]
    public override async Task<ActionResult<BusinessApplication>> Get(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var application = await _management.GetAsync(id, cancellationToken);
        return application is null ? NotFound() : Ok(application);
    }

    [HttpGet("{id}/connectors")]
    public async Task<ActionResult<IReadOnlyList<BusinessApplicationConnectorResponse>>> GetConnectors(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var connectors = await _management.GetConnectorsAsync(id, cancellationToken);
        return connectors is null ? NotFound() : Ok(connectors);
    }

    [HttpGet("connectors")]
    public async Task<ActionResult<IReadOnlyList<BusinessApplicationConnectorResponse>>> GetAllConnectors(
        CancellationToken cancellationToken)
    {
        return Ok(await _management.GetAllConnectorsAsync(cancellationToken));
    }

    [HttpGet("{id}/effectiveaccess")]
    public async Task<ActionResult<BusinessApplicationEffectiveAccessResponse>> GetEffectiveAccess(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var access = await _management.GetEffectiveAccessAsync(id, cancellationToken);
        return access is null ? NotFound() : Ok(access);
    }

    [HttpGet("{id}/stateimpact")]
    [ResourcePermission(BusinessApplicationPermissions.Activate, BusinessApplicationPermissions.Deactivate, BusinessApplicationPermissions.Delete)]
    public async Task<ActionResult<BusinessApplicationStateImpactPreview>> PreviewStateChange(
        Guid id,
        [FromQuery] string operation,
        CancellationToken cancellationToken)
    {
        try
        {
            var preview = await _management.PreviewStateChangeAsync(id, operation, cancellationToken);
            return preview is null ? NotFound() : Ok(preview);
        }
        catch (ValidationException error)
        {
            return BadRequest(new { message = error.Message });
        }
    }

    [HttpPost("{id}/connectors")]
    [ResourcePermission(BusinessApplicationPermissions.UpdateConnectors)]
    public async Task<ActionResult<BusinessApplicationConnectorResponse>> CreateConnector(
        Guid id,
        [FromBody] SaveBusinessApplicationConnectorRequest request,
        CancellationToken cancellationToken
    )
    {
        var validation = await _lifecycle.ValidateBusinessApplicationMutationAsync(id, cancellationToken);
        if (validation is not null)
        {
            return StatusCode((int)validation.Status, validation.Value);
        }
        var connector = await _management.CreateConnectorAsync(id, request, cancellationToken);
        return connector is null ? NotFound() : Ok(connector);
    }

    [HttpDelete("{id}/connectors/{connectorId}")]
    [ResourcePermission(BusinessApplicationPermissions.UpdateConnectors)]
    public async Task<IActionResult> DeleteConnector(
        Guid id,
        Guid connectorId,
        CancellationToken cancellationToken
    )
    {
        var validation = await _lifecycle.ValidateBusinessApplicationMutationAsync(id, cancellationToken);
        if (validation is not null)
        {
            return StatusCode((int)validation.Status, validation.Value);
        }
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _lifecycle.DeleteBusinessApplicationConnectorAsync(id, connectorId, cancellationToken,
                operationReason: reason);
            if (response.Value is AccessChangeTaskDto task)
                return StatusCode((int)response.Status, new
                {
                    deleted = task.ApplicationStatus == ModelChangeRequestStatuses.Applied,
                    businessApplicationId = id,
                    connectorId,
                    modelChangeTaskId = task.Id,
                    modelChangeStatus = task.ApplicationStatus
                });
            return StatusCode((int)response.Status, response.Value);
        }
        catch (System.Text.Json.JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("{id}/connectors/{connectorId}/testaccountresolution")]
    [ResourcePermission(ConnectorPermissions.TestConnection)]
    public async Task<ActionResult<ExternalAccountResolutionTestResultDto>> TestConnectorAccountResolution(
        Guid id,
        Guid connectorId,
        [FromBody] ExternalAccountResolutionTestRequest request,
        CancellationToken cancellationToken
    )
    {
        var internalLinkId = await _management.ResolveConnectorLinkInternalIdAsync(id, connectorId, cancellationToken);
        if (!internalLinkId.HasValue)
        {
            return NotFound();
        }
        var result = await _resolutionTest.TestByInternalIdAsync(internalLinkId.Value, request, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [NonAction]
    public override Task<ActionResult<BusinessApplication>> Create(
        [FromBody] BusinessApplication entity,
        CancellationToken cancellationToken
    )
    {
        return base.Create(entity, cancellationToken);
    }

    [HttpPost]
    [ResourcePermission(BusinessApplicationPermissions.Create)]
    public async Task<ActionResult<BusinessApplication>> CreatePublic(
        [FromBody] SaveBusinessApplicationRequest request,
        CancellationToken cancellationToken
    )
    {
        var created = await _management.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = created.PublicId }, created);
    }

    [HttpPost("definition")]
    [ResourcePermission(BusinessApplicationPermissions.Create)]
    public Task<ActionResult<BusinessApplicationDefinitionSaveResult>> SaveDefinition(
        [FromBody] SaveBusinessApplicationDefinitionRequest request,
        [FromServices] IBusinessApplicationDefinitionService definitions, CancellationToken cancellationToken)
        => SaveDefinitionAsync(null, request, definitions, cancellationToken);

    [HttpPut("{id}/definition")]
    [ResourcePermission(BusinessApplicationPermissions.Create, BusinessApplicationPermissions.UpdateAttributes,
        BusinessApplicationPermissions.Activate, BusinessApplicationPermissions.Deactivate, BusinessApplicationPermissions.UpdateConnectors,
        BusinessApplicationPermissions.UpdateExternalIdentifier, TechnicalRolePermissions.Create, TechnicalRolePermissions.UpdateAttributes,
        TechnicalRolePermissions.ChangeTechnicalComposition, TechnicalRolePermissions.Activate, TechnicalRolePermissions.Deactivate,
        TechnicalRolePermissions.Delete, TechnicalPermissionPermissions.Create, TechnicalPermissionPermissions.UpdateAttributes,
        TechnicalPermissionPermissions.Activate, TechnicalPermissionPermissions.Deactivate, TechnicalPermissionPermissions.Delete)]
    public Task<ActionResult<BusinessApplicationDefinitionSaveResult>> UpdateDefinition(
        Guid id, [FromBody] PutBusinessApplicationDefinitionRequest request,
        [FromServices] IBusinessApplicationDefinitionService definitions, CancellationToken cancellationToken)
        => SaveDefinitionAsync(id, request.ToSaveDefinitionRequest(), definitions, cancellationToken);

    private async Task<ActionResult<BusinessApplicationDefinitionSaveResult>> SaveDefinitionAsync(
        Guid? id, SaveBusinessApplicationDefinitionRequest request,
        IBusinessApplicationDefinitionService definitions, CancellationToken cancellationToken)
    {
        try { return Ok(await definitions.SaveAsync(id, request, cancellationToken)); }
        catch (ResourceVersionConflictException error) { return Conflict(new { message = error.Message }); }
    }

    [HttpPost("definition/approval-preview")]
    [HttpPost("{id}/definition/approval-preview")]
    [CancellableQuery]
    [ResourcePermission(BusinessApplicationPermissions.Create, BusinessApplicationPermissions.UpdateAttributes,
        BusinessApplicationPermissions.Activate, BusinessApplicationPermissions.Deactivate, BusinessApplicationPermissions.UpdateConnectors,
        BusinessApplicationPermissions.UpdateExternalIdentifier, TechnicalRolePermissions.Create, TechnicalRolePermissions.UpdateAttributes,
        TechnicalRolePermissions.ChangeTechnicalComposition, TechnicalRolePermissions.Activate, TechnicalRolePermissions.Deactivate,
        TechnicalRolePermissions.Delete, TechnicalPermissionPermissions.Create, TechnicalPermissionPermissions.UpdateAttributes,
        TechnicalPermissionPermissions.Activate, TechnicalPermissionPermissions.Deactivate, TechnicalPermissionPermissions.Delete)]
    public async Task<ActionResult<ApprovalPreviewDto>> PreviewDefinitionApprovals(
        [FromRoute] Guid? id, [FromBody] SaveBusinessApplicationDefinitionRequest request,
        [FromServices] IBusinessApplicationDefinitionService definitions,
        [FromServices] ICurrentSysUserService requester, CancellationToken cancellationToken)
    {
        if (requester.SysUserPublicId is not Guid requesterId) return Forbid();
        try { return Ok(await definitions.PreviewApprovalsAsync(id, request, requesterId, cancellationToken)); }
        catch (ResourceVersionConflictException error) { return Conflict(new ApiMessage(error.Message)); }
        catch (InvalidOperationException error) { return BadRequest(new ApiMessage(error.Message)); }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return BadRequest(new ApiMessage(error.Message)); }
    }

    [NonAction]
    public override Task<ActionResult<BusinessApplication>> Update(
        Guid id,
        [FromBody] BusinessApplication entity,
        CancellationToken cancellationToken
    )
    {
        return base.Update(id, entity, cancellationToken);
    }

    [HttpPut("{id}")]
    [ResourcePermission(BusinessApplicationPermissions.Create, BusinessApplicationPermissions.UpdateAttributes, BusinessApplicationPermissions.Activate, BusinessApplicationPermissions.Deactivate, BusinessApplicationPermissions.UpdateConnectors, BusinessApplicationPermissions.UpdateExternalIdentifier)]
    public async Task<ActionResult<BusinessApplication>> UpdatePublic(
        Guid id,
        [FromBody] PutBusinessApplicationRequest request,
        CancellationToken cancellationToken
    )
    {
        var validation = await _lifecycle.ValidateBusinessApplicationMutationAsync(id, cancellationToken);
        if (validation is not null)
        {
            return StatusCode((int)validation.Status, validation.Value);
        }
        try
        {
            var updated = await _management.UpdateAsync(id, request, cancellationToken);
            return updated is null ? NotFound() : Ok(updated);
        }
        catch (ResourceVersionConflictException error) { return Conflict(new { message = error.Message }); }
        catch (ValidationException) { return BadRequest(new { message = "Los datos de la Aplicación no son válidos." }); }
    }

    [HttpPatch("{id}")]
    [ResourcePermission(BusinessApplicationPermissions.Create, BusinessApplicationPermissions.UpdateAttributes, BusinessApplicationPermissions.Activate, BusinessApplicationPermissions.Deactivate, BusinessApplicationPermissions.UpdateConnectors, BusinessApplicationPermissions.UpdateExternalIdentifier)]
    public async Task<ActionResult<BusinessApplication>> Patch(
        Guid id, [FromBody] PatchRequest<PutBusinessApplicationRequest> request, CancellationToken cancellationToken)
    {
        var current = await _management.GetAsync(id, cancellationToken);
        if (current is null) return NotFound();
        if (!current.RowVersion.SequenceEqual(request.RowVersion))
            return Conflict(new { message = "La Aplicación cambió. Recargue y revise la edición." });
        PutBusinessApplicationRequest merged;
        try { merged = PartialUpdateContract<PutBusinessApplicationRequest>.Apply(
            PutBusinessApplicationRequest.From(current), request, _json); }
        catch (Exception error) when (error is JsonException or ValidationException)
        { return BadRequest(new { message = "Los cambios de la Aplicación no son válidos." }); }
        return await UpdatePublic(id, merged, cancellationToken);
    }

    [NonAction]
    public override Task<ActionResult<BusinessApplication>> UpdateViaPost(
        Guid id,
        BusinessApplication entity,
        CancellationToken cancellationToken
    )
    {
        return base.UpdateViaPost(id, entity, cancellationToken);
    }

    [HttpPost("{id}/update")]
    [ResourcePermission(BusinessApplicationPermissions.Create, BusinessApplicationPermissions.UpdateAttributes, BusinessApplicationPermissions.Activate, BusinessApplicationPermissions.Deactivate, BusinessApplicationPermissions.UpdateConnectors, BusinessApplicationPermissions.UpdateExternalIdentifier)]
    public Task<ActionResult<BusinessApplication>> UpdateViaPostPublic(
        Guid id,
        [FromBody] PutBusinessApplicationRequest request,
        CancellationToken cancellationToken
    )
    {
        return UpdatePublic(id, request, cancellationToken);
    }

    [HttpDelete("{id}")]
    [ResourcePermission(BusinessApplicationPermissions.Delete)]
    public override async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _lifecycle.DeleteBusinessApplicationAsync(id, cancellationToken, reason);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (System.Text.Json.JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [ResourcePermission(BusinessApplicationPermissions.Delete)]
    public override Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return Delete(id, cancellationToken);
    }
}
