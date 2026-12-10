using Microsoft.AspNetCore.Authorization;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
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

[Route("api/organizationunitpositions")]
[ResourcePermission(OrganizationUnitPermissions.Read)]
public sealed class OrganizationUnitPositionsController : DynamicPublicDtoCrudController<OrganizationUnitPosition, OrganizationUnitPositionResponse, CreateOrganizationUnitPositionRequest, OrganizationUnitPositionDynamicQueryDto>
{
    private readonly IOrganizationUnitPositionLifecycleService _lifecycle;
    private readonly IRelationshipPublicBoundaryService _boundary;

    public OrganizationUnitPositionsController(
        ICrudService<OrganizationUnitPosition> crud,
        IDynamicEntityQueryService<OrganizationUnitPosition> dynamicQueries,
        IOrganizationUnitPositionLifecycleService lifecycle,
        IRelationshipPublicBoundaryService boundary
    ) : base(crud, dynamicQueries)
    {
        _lifecycle = lifecycle;
        _boundary = boundary;
    }

    [HttpPost]
    [ResourcePermission(OrganizationUnitPermissions.AddPosition)]
    public override async Task<ActionResult<OrganizationUnitPositionResponse>> Create(
        [FromBody] CreateOrganizationUnitPositionRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var response = await _lifecycle.CreateAsync(request, cancellationToken);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("bulk")]
    [ResourcePermission(OrganizationUnitPermissions.AddPosition)]
    public async Task<IActionResult> CreateBulk(
        [FromBody] BulkCreateOrganizationUnitPositionsRequest request,
        CancellationToken cancellationToken
    )
    {
        try { return ToActionResult(await _lifecycle.CreateBulkAsync(request, cancellationToken)); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpGet("{id}/laborroles")]
    public async Task<IActionResult> GetLaborRoles(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _lifecycle.GetLaborRolesAsync(id, cancellationToken));
    }

    [HttpGet("byorganizationunit/{organizationUnitId}")]
    public async Task<IActionResult> GetEditorSnapshot(
        Guid organizationUnitId,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _lifecycle.GetEditorSnapshotAsync(organizationUnitId, cancellationToken));
    }

    [HttpPut("{id}/laborroles")]
    [ResourcePermission(OrganizationUnitPermissions.AddContextualLaborRole, OrganizationUnitPermissions.RemoveContextualLaborRole)]
    public async Task<IActionResult> SyncLaborRoles(
        Guid id,
        [FromBody] SyncOrganizationUnitPositionLaborRolesRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            Validator.ValidateObject(request, new ValidationContext(request), true);
            return ToActionResult(await _lifecycle.SyncLaborRolesAsync(id, request, cancellationToken));
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (ValidationException exception) { return BadRequest(new { error = exception.Message }); }
    }

    [HttpPut("{id}")]
    public override Task<ActionResult<OrganizationUnitPositionResponse>> Update(
        Guid id,
        [FromBody] CreateOrganizationUnitPositionRequest entity,
        CancellationToken cancellationToken
    )
    {
        return Task.FromResult<ActionResult<OrganizationUnitPositionResponse>>(
               BadRequest(new { message = "La relación entre Unidad Organizativa y Posición es inmutable. Elimine la anterior y cree otra." }));
    }

    public override Task<ActionResult<OrganizationUnitPositionResponse>> UpdateViaPost(
        Guid id,
        CreateOrganizationUnitPositionRequest entity,
        CancellationToken cancellationToken
    )
    {
        return Update(id, entity, cancellationToken);
    }

    [HttpDelete("{id}")]
    [ResourcePermission(OrganizationUnitPermissions.RemovePosition)]
    public override async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            return ToActionResult(await _lifecycle.DeleteAsync(id, cancellationToken, reason));
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [ResourcePermission(OrganizationUnitPermissions.RemovePosition)]
    public override Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return Delete(id, cancellationToken);
    }

    private ObjectResult ToActionResult(
        UseCaseResponse response
    )
    {
        return StatusCode((int)response.Status, response.Value);
    }

    protected override Task<OperationResult<OrganizationUnitPosition>> ResolveAsync(
        CreateOrganizationUnitPositionRequest request,
        CancellationToken cancellationToken
    )
    {
        return Task.FromResult(OperationResult<OrganizationUnitPosition>.Validation("La combinación Unidad Organizativa / Posición se administra mediante su ciclo de vida específico."));
    }

    protected override Task<OrganizationUnitPositionResponse> ToResponseAsync(
        OrganizationUnitPosition entity,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponseAsync(entity, cancellationToken);
    }

    protected override Task<IReadOnlyList<OrganizationUnitPositionResponse>> ToResponsesAsync(
        IReadOnlyCollection<OrganizationUnitPosition> entities,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponsesAsync(entities, cancellationToken);
    }
}
