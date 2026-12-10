using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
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

[Route("api/personadditionallaborroleassignments")]
[ResourcePermission(PersonPermissions.Read)]
public sealed class PersonAdditionalLaborRoleAssignmentsController : DynamicPublicDtoCrudController<PersonAdditionalLaborRoleAssignment, PersonAdditionalLaborRoleAssignmentResponse, SavePersonAdditionalLaborRoleAssignmentRequest, PersonAdditionalLaborRoleAssignmentDynamicQueryDto>
{
    private readonly IFormalOrganizationRelationshipLifecycleService _lifecycle;
    private readonly IRelationshipPublicBoundaryService _boundary;
    private readonly IAccessCatalogPublicBoundaryService _accessCatalogBoundary;

    public PersonAdditionalLaborRoleAssignmentsController(
        ICrudService<PersonAdditionalLaborRoleAssignment> crud,
        IDynamicEntityQueryService<PersonAdditionalLaborRoleAssignment> dynamicQueries,
        IFormalOrganizationRelationshipLifecycleService lifecycle,
        IRelationshipPublicBoundaryService boundary,
        IAccessCatalogPublicBoundaryService accessCatalogBoundary
    ) : base(crud, dynamicQueries)
    {
        _lifecycle = lifecycle;
        _boundary = boundary;
        _accessCatalogBoundary = accessCatalogBoundary;
    }

    [HttpPost]
    public override Task<ActionResult<PersonAdditionalLaborRoleAssignmentResponse>> Create(
        [FromBody] SavePersonAdditionalLaborRoleAssignmentRequest entity,
        CancellationToken cancellationToken
    )
    {
        return Task.FromResult<ActionResult<PersonAdditionalLaborRoleAssignmentResponse>>(Conflict(new
               {
                   code = "person-additional-labor-role-assignment-requires-governed-create",
                   message = "El Rol Laboral adicional debe asignarse mediante /api/persons/{personId}/laborroles/{laborRoleId}/assignimpact."
               }));
    }

    [HttpPut("{id}")]
    public override Task<ActionResult<PersonAdditionalLaborRoleAssignmentResponse>> Update(
        Guid id,
        [FromBody] SavePersonAdditionalLaborRoleAssignmentRequest entity,
        CancellationToken cancellationToken
    )
    {
        return Task.FromResult<ActionResult<PersonAdditionalLaborRoleAssignmentResponse>>(Conflict(new
               {
                   code = "person-additional-labor-role-assignment-does-not-support-generic-update",
                   message = "La asignación no admite edición CRUD. Debe quitarse mediante el proceso gobernado y crearse una fila nueva."
               }));
    }

    public override Task<ActionResult<PersonAdditionalLaborRoleAssignmentResponse>> UpdateViaPost(
        Guid id,
        SavePersonAdditionalLaborRoleAssignmentRequest entity,
        CancellationToken cancellationToken
    )
    {
        return Update(id, entity, cancellationToken);
    }

    [HttpDelete("{id}")]
    [ResourcePermission(PersonPermissions.RemoveAdditionalLaborRole)]
    public override async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var assignment = await Crud.GetByPublicIdAsync(id, cancellationToken);
        if (assignment is null)
        {
            return NotFound();
        }

        UseCaseResponse response;
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            response = await _lifecycle.DeletePersonAdditionalLaborRoleAssignmentByInternalIdAsync(
                assignment.Id, cancellationToken, reason);
        }
        catch (JsonException) { return BadRequest(new { error = "El Motivo de la eliminación no es válido." }); }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return BadRequest(new { error = error.Message }); }
        if (response.Value is AccessImpactResultDto result)
        {
            var publicResponse = await _accessCatalogBoundary.ToResponseAsync(result, cancellationToken);
            return result.Success ? Ok(publicResponse) : Conflict(publicResponse);
        }
        return StatusCode((int)response.Status, response.Value);
    }

    [ResourcePermission(PersonPermissions.RemoveAdditionalLaborRole)]
    public override Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return Delete(id, cancellationToken);
    }

    protected override Task<OperationResult<PersonAdditionalLaborRoleAssignment>> ResolveAsync(
        SavePersonAdditionalLaborRoleAssignmentRequest request,
        CancellationToken cancellationToken
    )
    {
        return Task.FromResult(OperationResult<PersonAdditionalLaborRoleAssignment>.Validation("La asignación adicional se administra mediante el proceso gobernado de impacto."));
    }

    protected override Task<PersonAdditionalLaborRoleAssignmentResponse> ToResponseAsync(
        PersonAdditionalLaborRoleAssignment entity,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponseAsync(entity, cancellationToken);
    }

    protected override Task<IReadOnlyList<PersonAdditionalLaborRoleAssignmentResponse>> ToResponsesAsync(
        IReadOnlyCollection<PersonAdditionalLaborRoleAssignment> entities,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponsesAsync(entities, cancellationToken);
    }
}
