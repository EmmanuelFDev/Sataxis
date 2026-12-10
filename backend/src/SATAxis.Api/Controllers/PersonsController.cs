using SATAxis.Api.Middleware;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System.Text.Json;
using System.Security.Claims;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Agile;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

using SATAxis.Api.Security;
using SATAxis.Application.Auth;
namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/persons")]
[ResourcePermission(PersonPermissions.Read)]
public sealed class PersonsController : DynamicEntityQueryController<Person, PersonDynamicQueryDto>
{
    private IManualBusinessActionService ManualActions => _manualActions ?? throw new InvalidOperationException("No está disponible el gobierno de operaciones manuales.");
    private readonly IManualBusinessActionService? _manualActions;
    private readonly IPersonPublicBoundaryService _personBoundary;
    private readonly IPersonWorkspaceQueryService _workspace;
    private readonly IAccessImpactService _impact;
    private readonly IAgileGovernanceStore _agile;
    private readonly IAccessChangeTaskApplicationService _accessTasks;
    private readonly IFormalOrganizationLifecycleService _lifecycle;
    private readonly IPersonIntegralCreationService _integralCreation;
    private readonly IAccessCatalogPublicBoundaryService _accessCatalogBoundary;
    private readonly JsonSerializerOptions _jsonOptions;

    public PersonsController(
        ICrudService<Person> crud,
        IDynamicEntityQueryService<Person> dynamicQueries,
        IPersonPublicBoundaryService personBoundary,
        IPersonWorkspaceQueryService workspace,
        IAccessImpactService impact,
        IAgileGovernanceStore agile,
        IAccessChangeTaskApplicationService accessTasks,
        IFormalOrganizationLifecycleService lifecycle,
        IPersonIntegralCreationService integralCreation,
        IAccessCatalogPublicBoundaryService accessCatalogBoundary,
        IOptions<JsonOptions>? jsonOptions = null,
        IManualBusinessActionService? manualActions = null
    ) : base(crud, dynamicQueries)
    {
        _manualActions = manualActions;
        _personBoundary = personBoundary;
        _workspace = workspace;
        _impact = impact;
        _agile = agile;
        _accessTasks = accessTasks;
        _lifecycle = lifecycle;
        _integralCreation = integralCreation;
        _accessCatalogBoundary = accessCatalogBoundary;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<PersonResponse>>> List(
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
        var result = await Crud.ListAsync(new PagedRequest(page, pageSize, search, sortBy, sortDir, filters), cancellationToken);
        var items = await _personBoundary.ToResponsesAsync(result.Items, cancellationToken);
        return Ok(new PagedResult<PersonResponse>(items, result.Total, result.Page, result.PageSize));
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<PersonResponse>> Get(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var person = await Crud.GetByPublicIdAsync(id, cancellationToken);
        return person is null ? NotFound() : Ok(await _personBoundary.ToResponseAsync(person, cancellationToken));
    }

    [HttpPost]
    [ResourcePermission(PersonPermissions.Create)]
    public async Task<IActionResult> Create(
        [FromBody] SavePersonRequest request,
        CancellationToken cancellationToken
    )
    {
        var result = await _integralCreation.CreateAsync(new(request, [], [], [], request.OperationReason), cancellationToken);
        if (result.Status == UseCaseHttpStatus.Created && result.Value is PersonResponse person)
            return CreatedAtAction(nameof(Get), new { id = person.Id }, person);
        return ToActionResult(result);
    }

    [HttpPost("integral/accountpreview")]
    [ResourcePermission(PersonPermissions.Create)]
    [CancellableQuery]
    public async Task<IActionResult> PreviewIntegralAccounts([FromBody] CreateIntegralPersonRequest request, CancellationToken ct)
    {
        return ToActionResult(await _integralCreation.PreviewLogicalAccountsAsync(request, ct));
    }

    [HttpPost("integral")]
    [ResourcePermission(PersonPermissions.Create)]
    public async Task<IActionResult> CreateIntegral(
        [FromBody] CreateIntegralPersonRequest request,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _integralCreation.CreateAsync(request, cancellationToken));
    }

    [HttpDelete("{id}")]
    [ResourcePermission(PersonPermissions.Delete)]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken,
        [FromQuery] string? linkedUserAction = null
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var actor = Guid.TryParse(User?.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId) ? actorId : (Guid?)null;
            var response = await _lifecycle.DeletePersonAsync(id, cancellationToken, reason, linkedUserAction,
                actor: actor);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (JsonException)
        {
            return BadRequest(new { error = "El Motivo de la eliminación no es válido." });
        }
        catch (System.ComponentModel.DataAnnotations.ValidationException exception)
        {
            return BadRequest(new { error = exception.Message });
        }
    }

    [HttpPost("{id}/delete")]
    [ResourcePermission(PersonPermissions.Delete)]
    public Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken,
        [FromQuery] string? linkedUserAction = null
    )
    {
        return Delete(id, cancellationToken, linkedUserAction);
    }

    [HttpGet("{id}/lifecycle-impact")]
    [ResourcePermission(PersonPermissions.Activate, PersonPermissions.Deactivate, PersonPermissions.Delete)]
    public async Task<IActionResult> LifecycleImpact(Guid id, CancellationToken cancellationToken) =>
        ToActionResult(await _lifecycle.ReadPersonLifecycleImpactAsync(id, cancellationToken));

    [HttpPut("{id}")]
    [ResourcePermission(PersonPermissions.UpdateAttributes, PersonPermissions.Activate, PersonPermissions.Deactivate)]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] PutPersonRequest request,
        CancellationToken cancellationToken
    )
    {
        var current = await Crud.GetByPublicIdAsync(id, cancellationToken);
        if (current is null)
        {
            return NotFound();
        }
        if (request.RowVersion is not { Length: 8 })
            return BadRequest(new { error = "Debe indicar la versión leída de la Identidad." });
        if (!current.RowVersion.SequenceEqual(request.RowVersion))
            return Conflict(new { error = "La Identidad cambió desde su lectura. Recargue los datos antes de guardar." });
        var resolution = await _personBoundary.ResolveWriteAsync(request.ToSaveRequest(), cancellationToken);
        if (resolution.Error is not null)
        {
            return ToActionResult(resolution.Error);
        }
        var entity = resolution.Person!;
        entity.RowVersion = request.RowVersion.ToArray();
        var response = await _accessTasks.UpdatePersonByInternalIdAsync(current.Id, entity, cancellationToken,
            request.RequestedProperties?.Where(name => name != "linkedUserAction").ToArray(), request.OperationReason,
            request.LinkedUserAction);
        if (response.Value is Person updated)
        {
            return StatusCode((int)response.Status, await _personBoundary.ToResponseAsync(updated, cancellationToken));
        }
        return StatusCode((int)response.Status, response.Value);
    }

    [HttpPost("{id}/update")]
    [ResourcePermission(PersonPermissions.UpdateAttributes, PersonPermissions.Activate, PersonPermissions.Deactivate)]
    public Task<IActionResult> UpdateViaPost(
        Guid id,
        [FromBody] PutPersonRequest request,
        CancellationToken cancellationToken
    )
    {
        return Update(id, request, cancellationToken);
    }

    [HttpPatch("{id}")]
    [ResourcePermission(PersonPermissions.UpdateAttributes, PersonPermissions.Activate, PersonPermissions.Deactivate)]
    public async Task<IActionResult> Patch(Guid id, [FromBody] PatchRequest<PutPersonRequest> request, CancellationToken cancellationToken)
    {
        var current = await Crud.GetByPublicIdAsync(id, cancellationToken);
        if (current is null) return NotFound();
        if (!current.RowVersion.SequenceEqual(request.RowVersion))
            return Conflict(new { error = "La Identidad cambió desde su lectura. Recargue los datos antes de guardar." });
        try
        {
            var baseline = PutPersonRequest.From(await _personBoundary.ToResponseAsync(current, cancellationToken));
            var merged = PartialUpdateContract<PutPersonRequest>.Apply(baseline, request, _jsonOptions);
            return await Update(id, merged, cancellationToken);
        }
        catch (System.Text.Json.JsonException)
        {
            return BadRequest(new { error = "Los valores del cambio no coinciden con el contrato de Identidad." });
        }
        catch (System.ComponentModel.DataAnnotations.ValidationException exception)
        {
            return BadRequest(new { error = exception.Message });
        }
    }

    [HttpGet("pagemetrics")]
    public async Task<IActionResult> PageMetrics(
        [FromQuery] Guid[] ids,
        CancellationToken cancellationToken
    )
    {
        return Ok(await _workspace.GetPageMetricsAsync(ids ?? Array.Empty<Guid>(), cancellationToken));
    }

    [HttpGet("{id}/accounts")]
    [ResourcePermission(AccountPermissions.Read)]
    public async Task<IActionResult> Accounts(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _workspace.GetAccountsAsync(id, cancellationToken));
    }

    [HttpGet("{id}/accountgoverneddetails")]
    [ResourcePermission(AccountPermissions.Read)]
    public async Task<ActionResult<IReadOnlyList<AccountGovernedDetailStateDto>>> AccountGovernedDetails(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var details = await _accessCatalogBoundary.GetPersonAccountGovernedDetailsAsync(id, cancellationToken);
        return details is null ? NotFound() : Ok(details);
    }

    [HttpGet("{id}/organizationalassignments/details")]
    [HttpGet("{id}/positions/details")]
    public async Task<IActionResult> OrganizationalAssignmentDetails(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _workspace.GetOrganizationalAssignmentDetailsAsync(id, cancellationToken));
    }

    [HttpGet("{id}/organizationalassignments/{assignmentId}/history")]
    public async Task<IActionResult> OrganizationalAssignmentHistory(Guid id, Guid assignmentId,
        [FromQuery] GovernedOperationHistoryQuery query, CancellationToken cancellationToken)
        => ToActionResult(await _workspace.GetOrganizationalAssignmentHistoryAsync(id, assignmentId, query, cancellationToken));

    [HttpGet("{id}/organizationalmovements/{movementId}/history")]
    public async Task<IActionResult> OrganizationalMovementHistory(Guid id, Guid movementId,
        [FromQuery] GovernedOperationHistoryQuery query, CancellationToken cancellationToken)
        => ToActionResult(await _workspace.GetOrganizationalMovementHistoryAsync(id, movementId, query, cancellationToken));

    [HttpGet("{id}/laborroles/details")]
    public async Task<IActionResult> LaborRoleDetails(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _workspace.GetLaborRoleDetailsAsync(id, cancellationToken));
    }

    [HttpGet("{id}/formalassignments")]
    public async Task<IActionResult> FormalAssignments(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _workspace.GetFormalAssignmentsAsync(id, cancellationToken));
    }

    [HttpPost("{id}/laborroles/{laborRoleId}/assignimpact/accountpreview")]
    [ResourcePermission(PersonPermissions.AddAdditionalLaborRole)]
    [CancellableQuery]
    public async Task<IActionResult> PreviewLaborRoleAccounts(Guid id, Guid laborRoleId, CancellationToken ct)
    {
        var result = await _impact.PreviewLaborRoleAccountsAsync(id, laborRoleId, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("{id}/laborroles/{laborRoleId}/assignimpact")]
    [ResourcePermission(PersonPermissions.AddAdditionalLaborRole)]
    public async Task<IActionResult> AssignLaborRoleWithImpact(
        Guid id,
        Guid laborRoleId,
        [FromBody] PersonAccessImpactRequest? request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var result = await _impact.AssignLaborRoleAsync(
                id, laborRoleId, (request ?? new PersonAccessImpactRequest()).ToCommand(), cancellationToken);
            return result is null ? NotFound() : Ok(await _accessCatalogBoundary.ToResponseAsync(result, cancellationToken));
        }
        catch (ResourceVersionConflictException error) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, error)); }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("{id}/laborroleassignments/{assignmentId}/removeimpact")]
    [ResourcePermission(PersonPermissions.RemoveAdditionalLaborRole)]
    public async Task<IActionResult> RemoveLaborRoleWithImpact(
        Guid id,
        Guid assignmentId,
        [FromBody] PersonAccessImpactRequest? request,
        CancellationToken cancellationToken
    )
    {
        var result = await _impact.RemoveLaborRoleAssignmentAsync(
            id, assignmentId, (request ?? new PersonAccessImpactRequest()).ToCommand(), cancellationToken);
        return result is null ? NotFound() : Ok(await _accessCatalogBoundary.ToResponseAsync(result, cancellationToken));
    }

    [HttpPost("{id}/applyaccessmodel")]
    [ResourcePermission(PersonPermissions.SynchronizeAccess)]
    public async Task<IActionResult> ApplyAccessModel(
        Guid id,
        [FromBody] PersonAccessImpactRequest? request,
        CancellationToken cancellationToken
    )
    {
        if (request is null)
            return BadRequest(new { error = "Debe indicar el alcance de la sincronización." });
        var selection = new AccountAccessSynchronizationSelection(request.ApplicationScope, request.AccountIds);
        if (selection.GetValidationError() is string selectionError)
            return BadRequest(new { error = selectionError });
        if (!request.Execute || request.DryRun)
            return BadRequest(new { error = "La sincronización requiere ejecución para obtener una observación nueva de las plataformas." });
        var personId = await _workspace.ResolveInternalPersonIdAsync(id, cancellationToken);
        if (!personId.HasValue)
            return NotFound();
        return ToActionResult(await ManualActions.RequestPersonSynchronizationAsync(id, request.Reason ?? string.Empty, selection, cancellationToken));
    }

    [HttpPost("{id}/applyaccessmodel/approval-preview")]
    [ResourcePermission(PersonPermissions.SynchronizeAccess)]
    [CancellableQuery]
    public async Task<IActionResult> PreviewAccessModelApprovals(Guid id, [FromBody] AccountAccessSynchronizationSelection selection,
        [FromServices] ICurrentSysUserService requester, CancellationToken ct)
    {
        if (requester.SysUserPublicId is not Guid userId) return Forbid();
        try { return ToActionResult(await ManualActions.PreviewPersonSynchronizationAsync(id, selection, userId, ct)); }
        catch (InvalidOperationException error) { return BadRequest(new ApiMessage(error.Message)); }
    }

    [HttpGet("{id}/personroleassignments/details")]
    public async Task<IActionResult> PersonAgileRoleAssignmentDetails(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var personId = await _workspace.ResolveInternalPersonIdAsync(id, cancellationToken);
        if (!personId.HasValue)
        {
            return NotFound();
        }
        return Ok(await _agile.GetPersonAgileRoleAssignmentsAsync(personId.Value, null, 300, cancellationToken));
    }

    [HttpGet("{id}/accesssummary")]
    public async Task<IActionResult> AccessSummary(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _workspace.GetAccessSummaryAsync(id, cancellationToken));
    }

    [HttpGet("{id}/summary")]
    public async Task<IActionResult> Summary(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _workspace.GetSummaryAsync(id, cancellationToken));
    }

    private ObjectResult ToActionResult(
        UseCaseResponse response
    )
    {
        return StatusCode((int)response.Status, response.Value);
    }
}
