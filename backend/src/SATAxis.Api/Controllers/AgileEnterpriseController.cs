using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SATAxis.Api.Services;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/agile")]
[Authorize]
public sealed class AgileEnterpriseController : ControllerBase
{
    private readonly IAgileEnterpriseService _service;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly GovernedOperationsRealtimeNotifier? _realtime;
    private readonly IResourcePermissionEvaluator? _permissions;
    public AgileEnterpriseController(
        IAgileEnterpriseService service,
        IOptions<JsonOptions>? jsonOptions = null,
        GovernedOperationsRealtimeNotifier? realtime = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _service = service;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new(JsonSerializerDefaults.Web);
        _realtime = realtime;
        _permissions = permissions;
    }

    [HttpGet("overview")]
    [ResourcePermission(AgileTribePermissions.Read)]
    [ResourcePermission(AgileSquadPermissions.Read)]
    [ResourcePermission(AgileChapterPermissions.Read)]
    [ResourcePermission(AgileGuildPermissions.Read)]
    public async Task<ActionResult<AgileTransverseOverview>> Overview(
        [FromQuery] string? search,
        [FromQuery] string? status,
        [FromQuery] string? kind,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        return Ok(await _service.GetOverviewAsync(search, cancellationToken, status, page, pageSize, kind, sortBy, sortDir));
    }

    [HttpGet("{kind:regex(^(tribes|squads|chapters|guilds)$)}")]
    public async Task<IActionResult> Structures(
        string kind,
        [FromQuery] string? search,
        [FromQuery] string? status,
        [FromQuery] Guid? businessProcessId,
        [FromQuery] Guid? tribeId,
        [FromQuery] string? validityBucket,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 30,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        await RequireStructureAsync(kind, cancellationToken);
        return Ok(await _service.SearchStructuresAsync(
            NormalizeStructureRoute(kind),
            search,
            page,
            pageSize,
            cancellationToken,
            businessProcessId,
            status,
            sortBy,
            sortDir,
            tribeId,
            validityBucket));
    }

    [HttpGet("{kind:regex(^(tribes|squads|chapters|guilds)$)}/{id}")]
    public async Task<ActionResult<AgileStructureModel>> Structure(
        string kind,
        Guid id,
        CancellationToken cancellationToken
    )
    {
        await RequireStructureAsync(kind, cancellationToken);
        var model = await _service.GetStructureAsync(NormalizeStructureRoute(kind), id, cancellationToken);
        return model is null ? NotFound(new { error = "No se encontró la estructura Agile." }) : Ok(model);
    }

    [HttpPost("{kind:regex(^(tribes|squads|chapters|guilds)$)}")]
    public async Task<ActionResult<AgileStructureModel>> CreateStructure(
        string kind,
        [FromBody] SaveAgileStructureRequest request,
        CancellationToken cancellationToken
    )
    {
        await RequireStructureAsync(kind, cancellationToken, ExecutionOperationTypes.Create);
        var result = await _service.SaveStructureAsync(NormalizeStructureRoute(kind), null, request, cancellationToken);
        await PublishListCompositionAsync(NormalizeStructureRoute(kind), result.Id);
        return Ok(result);
    }

    [HttpPut("tribes/{id}")]
    [ResourcePermission(AgileTribePermissions.Read)]
    [ResourcePermission(AgileTribePermissions.Create, AgileTribePermissions.UpdateAttributes, AgileTribePermissions.UpdateValidity, AgileTribePermissions.Activate, AgileTribePermissions.Deactivate)]
    public Task<ActionResult<AgileStructureModel>> UpdateTribe(Guid id, [FromBody] PutAgileTribeRequest request, CancellationToken cancellationToken) =>
        UpdateStructure(AgileStructureKinds.Tribe, id, request, value => value.ToSaveRequest(), cancellationToken);

    [HttpPatch("tribes/{id}")]
    [ResourcePermission(AgileTribePermissions.Read)]
    [ResourcePermission(AgileTribePermissions.Create, AgileTribePermissions.UpdateAttributes, AgileTribePermissions.UpdateValidity, AgileTribePermissions.Activate, AgileTribePermissions.Deactivate)]
    public Task<ActionResult<AgileStructureModel>> PatchTribe(Guid id, [FromBody] PatchRequest<PutAgileTribeRequest> request, CancellationToken cancellationToken) =>
        PatchStructure(AgileStructureKinds.Tribe, id, request, PutAgileTribeRequest.From, value => value.ToSaveRequest(), cancellationToken);

    [HttpPut("squads/{id}")]
    [ResourcePermission(AgileSquadPermissions.Read)]
    [ResourcePermission(AgileSquadPermissions.Create, AgileSquadPermissions.UpdateAttributes, AgileSquadPermissions.UpdateValidity, AgileSquadPermissions.Activate, AgileSquadPermissions.Deactivate)]
    public Task<ActionResult<AgileStructureModel>> UpdateSquad(Guid id, [FromBody] PutAgileSquadRequest request, CancellationToken cancellationToken) =>
        UpdateStructure(AgileStructureKinds.Squad, id, request, value => value.ToSaveRequest(), cancellationToken);

    [HttpPatch("squads/{id}")]
    [ResourcePermission(AgileSquadPermissions.Read)]
    [ResourcePermission(AgileSquadPermissions.Create, AgileSquadPermissions.UpdateAttributes, AgileSquadPermissions.UpdateValidity, AgileSquadPermissions.Activate, AgileSquadPermissions.Deactivate)]
    public Task<ActionResult<AgileStructureModel>> PatchSquad(Guid id, [FromBody] PatchRequest<PutAgileSquadRequest> request, CancellationToken cancellationToken) =>
        PatchStructure(AgileStructureKinds.Squad, id, request, PutAgileSquadRequest.From, value => value.ToSaveRequest(), cancellationToken);

    [HttpPut("chapters/{id}")]
    [ResourcePermission(AgileChapterPermissions.Read)]
    [ResourcePermission(AgileChapterPermissions.Create, AgileChapterPermissions.UpdateAttributes, AgileChapterPermissions.Activate, AgileChapterPermissions.Deactivate)]
    public Task<ActionResult<AgileStructureModel>> UpdateChapter(Guid id, [FromBody] PutAgileChapterRequest request, CancellationToken cancellationToken) =>
        UpdateStructure(AgileStructureKinds.Chapter, id, request, value => value.ToSaveRequest(), cancellationToken);

    [HttpPatch("chapters/{id}")]
    [ResourcePermission(AgileChapterPermissions.Read)]
    [ResourcePermission(AgileChapterPermissions.Create, AgileChapterPermissions.UpdateAttributes, AgileChapterPermissions.Activate, AgileChapterPermissions.Deactivate)]
    public Task<ActionResult<AgileStructureModel>> PatchChapter(Guid id, [FromBody] PatchRequest<PutAgileChapterRequest> request, CancellationToken cancellationToken) =>
        PatchStructure(AgileStructureKinds.Chapter, id, request, PutAgileChapterRequest.From, value => value.ToSaveRequest(), cancellationToken);

    [HttpPut("guilds/{id}")]
    [ResourcePermission(AgileGuildPermissions.Read)]
    [ResourcePermission(AgileGuildPermissions.Create, AgileGuildPermissions.UpdateAttributes, AgileGuildPermissions.Activate, AgileGuildPermissions.Deactivate)]
    public Task<ActionResult<AgileStructureModel>> UpdateGuild(Guid id, [FromBody] PutAgileGuildRequest request, CancellationToken cancellationToken) =>
        UpdateStructure(AgileStructureKinds.Guild, id, request, value => value.ToSaveRequest(), cancellationToken);

    [HttpPatch("guilds/{id}")]
    [ResourcePermission(AgileGuildPermissions.Read)]
    [ResourcePermission(AgileGuildPermissions.Create, AgileGuildPermissions.UpdateAttributes, AgileGuildPermissions.Activate, AgileGuildPermissions.Deactivate)]
    public Task<ActionResult<AgileStructureModel>> PatchGuild(Guid id, [FromBody] PatchRequest<PutAgileGuildRequest> request, CancellationToken cancellationToken) =>
        PatchStructure(AgileStructureKinds.Guild, id, request, PutAgileGuildRequest.From, value => value.ToSaveRequest(), cancellationToken);

    private async Task<ActionResult<AgileStructureModel>> UpdateStructure<TPut>(string kind, Guid id, TPut request,
        Func<TPut, SaveAgileStructureRequest> map, CancellationToken cancellationToken) where TPut : PutRequest
    {
        if (await _service.GetStructureAsync(kind, id, cancellationToken) is null) return NotFound();
        try
        {
            Validator.ValidateObject(request, new ValidationContext(request), true);
            var result = await _service.SaveStructureAsync(kind, id, map(request), cancellationToken);
            await PublishRowChangedAsync(kind, id);
            return Ok(result);
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (ValidationException exception) { return BadRequest(new { error = exception.Message }); }
    }

    private async Task<ActionResult<AgileStructureModel>> PatchStructure<TPut>(string kind, Guid id, PatchRequest<TPut> request,
        Func<AgileStructureModel, TPut> project, Func<TPut, SaveAgileStructureRequest> map, CancellationToken cancellationToken) where TPut : PutRequest
    {
        var current = await _service.GetStructureAsync(kind, id, cancellationToken);
        if (current is null) return NotFound();
        try
        {
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), Convert.FromBase64String(current.RowVersion));
            return await UpdateStructure(kind, id, PartialUpdateContract<TPut>.Apply(project(current), request, _jsonOptions), map, cancellationToken);
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (Exception exception) when (exception is ValidationException or JsonException)
        { return BadRequest(new { error = "El cambio contiene un valor no admitido por el contrato de actualización." }); }
    }

    [HttpDelete("{kind:regex(^(tribes|squads|chapters|guilds)$)}/{id}")]
    public async Task<IActionResult> DeleteStructure(
        string kind,
        Guid id,
        [FromQuery] string? reason,
        CancellationToken cancellationToken
    )
    {
        await RequireStructureAsync(kind, cancellationToken, ExecutionOperationTypes.Delete);
        await _service.DeleteStructureAsync(NormalizeStructureRoute(kind), id, reason, cancellationToken);
        await PublishListCompositionAsync(NormalizeStructureRoute(kind), id);
        return NoContent();
    }

    [HttpGet("roles")]
    [ResourcePermission(AgileRolePermissions.Read)]
    public async Task<IActionResult> Roles(
        [FromQuery] string? search,
        [FromQuery] string? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 30,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        return Ok(await _service.SearchRolesAsync(search, page, pageSize, cancellationToken, status, sortBy, sortDir));
    }

    [HttpGet("structureroleconfigurations")]
    [ResourcePermission(AgileRolePermissions.Read)]
    public async Task<IActionResult> StructureRoleConfigurations(
        [FromQuery] string? structureType,
        [FromQuery] Guid? structureId,
        [FromQuery] Guid? agileRoleId,
        [FromQuery] string? search,
        [FromQuery] string? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 30,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        return Ok(await _service.SearchStructureRoleConfigurationsAsync(structureType, structureId, agileRoleId, search, page, pageSize, cancellationToken, sortBy, sortDir, status));
    }

    [HttpGet("structureroleconfigurations/{id}")]
    [ResourcePermission(AgileRolePermissions.Read)]
    public async Task<ActionResult<AgileStructureRoleConfigurationItem>> GetStructureRoleConfiguration(
        Guid id,
        CancellationToken cancellationToken)
    {
        var page = await _service.SearchStructureRoleConfigurationsAsync(
            null, null, null, null, 1, 1, cancellationToken, configurationId: id);
        var item = page.Items.SingleOrDefault();
        return item is null ? NotFound() : Ok(item);
    }

    [HttpPost("structureroleconfigurations")]
    [ResourcePermission(AgileRolePermissions.Read)]
    [ResourcePermission(AgileRolePermissions.AssignStructureRole)]
    public async Task<ActionResult<AgileStructureRoleConfigurationItem>> AddStructureRoleConfiguration(
        [FromBody] SaveAgileStructureRoleConfigurationRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var result = await _service.AddStructureRoleConfigurationAsync(request, cancellationToken);
            await PublishListCompositionAsync(ModelActionExecutionPolicies.AgileStructureRoleConfigurationEntityType, result.Id);
            return Ok(result);
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (ValidationException exception) { return BadRequest(new { error = exception.Message }); }
    }

    [HttpPut("structureroleconfigurations/{id}")]
    [ResourcePermission(AgileRolePermissions.Read)]
    [ResourcePermission(AgileRolePermissions.AssignStructureRole, AgileRolePermissions.ActivateStructureRole,
        AgileRolePermissions.DeactivateStructureRole, AgileRolePermissions.UpdateStructureRoleValidity, AgileRolePermissions.ChangeTechnicalComposition)]
    public async Task<ActionResult<AgileStructureRoleConfigurationItem>> UpdateStructureRoleConfiguration(
        Guid id,
        [FromBody] PutAgileStructureRoleConfigurationRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var result = await _service.UpdateStructureRoleConfigurationAsync(id, request.ToSaveRequest(), cancellationToken);
            await PublishRowChangedAsync(ModelActionExecutionPolicies.AgileStructureRoleConfigurationEntityType, id);
            return Ok(result);
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (ValidationException exception) { return BadRequest(new { error = exception.Message }); }
    }

    [HttpPatch("structureroleconfigurations/{id}")]
    [ResourcePermission(AgileRolePermissions.Read)]
    [ResourcePermission(AgileRolePermissions.AssignStructureRole, AgileRolePermissions.ActivateStructureRole,
        AgileRolePermissions.DeactivateStructureRole, AgileRolePermissions.UpdateStructureRoleValidity, AgileRolePermissions.ChangeTechnicalComposition)]
    public async Task<ActionResult<AgileStructureRoleConfigurationItem>> PatchStructureRoleConfiguration(
        Guid id,
        [FromBody] PatchRequest<PutAgileStructureRoleConfigurationRequest> request,
        CancellationToken cancellationToken)
    {
        var page = await _service.SearchStructureRoleConfigurationsAsync(
            null, null, null, null, 1, 1, cancellationToken, configurationId: id);
        var current = page.Items.SingleOrDefault();
        if (current is null) return NotFound();
        try
        {
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), Convert.FromBase64String(current.RowVersion));
            var updated = PartialUpdateContract<PutAgileStructureRoleConfigurationRequest>.Apply(
                PutAgileStructureRoleConfigurationRequest.From(current), request, _jsonOptions);
            return await UpdateStructureRoleConfiguration(id, updated, cancellationToken);
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (Exception exception) when (exception is ValidationException or JsonException)
        { return BadRequest(new { error = "El cambio contiene un valor no admitido por el contrato de actualización." }); }
    }

    [HttpDelete("structureroleconfigurations/{id}")]
    [ResourcePermission(AgileRolePermissions.Read)]
    [ResourcePermission(AgileRolePermissions.RemoveStructureRole)]
    public async Task<IActionResult> RemoveStructureRoleConfiguration(
        Guid id,
        [FromQuery] string? reason,
        CancellationToken cancellationToken,
        [FromQuery] string? rowVersion = null
    )
    {
        try
        {
            await _service.RemoveStructureRoleConfigurationAsync(id, reason, cancellationToken, rowVersion);
            await PublishListCompositionAsync(ModelActionExecutionPolicies.AgileStructureRoleConfigurationEntityType, id);
            return Ok(new { removed = true, id, queued = true });
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (ValidationException exception) { return BadRequest(new { error = exception.Message }); }
    }

    [HttpGet("personroleassignments")]
    [ResourcePermission(PersonPermissions.Read)]
    public async Task<IActionResult> PersonAgileRoleAssignments(
        [FromQuery] Guid? personId,
        [FromQuery] string? structureType,
        [FromQuery] Guid? structureId,
        [FromQuery] Guid? agileRoleId,
        [FromQuery] string? search,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 30,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        return Ok(await _service.SearchPersonAgileRoleAssignmentsAsync(personId, structureType, structureId, search, page, pageSize, cancellationToken, sortBy, sortDir, agileRoleId));
    }

    [HttpGet("personroleassignments/table")]
    [ResourcePermission(PersonPermissions.Read)]
    public async Task<IActionResult> PersonAgileRoleAssignmentsTable(
        [FromQuery] PersonAgileAssignmentTableRequest request, CancellationToken ct)
    {
        try { return Ok(await _service.SearchPersonAgileRoleAssignmentsTableAsync(request, ct)); }
        catch (ValidationException exception) { return BadRequest(new { error = exception.Message }); }
        catch (InvalidOperationException exception) { return BadRequest(new { error = exception.Message }); }
    }

    [HttpPost("personroleassignments/availability")]
    [SATAxis.Api.Middleware.CancellableQuery]
    [ResourcePermission(PersonPermissions.Read)]
    public async Task<IActionResult> PersonAgileRoleAssignmentAvailability(
        [FromBody] SavePersonAgileRoleAssignmentRequest request, CancellationToken ct)
    {
        try
        {
            await _service.ValidatePersonAgileRoleAssignmentAvailabilityAsync(request, ct);
            return NoContent();
        }
        catch (ValidationException exception) { return BadRequest(new { error = exception.Message }); }
        catch (InvalidOperationException exception) { return BadRequest(new { error = exception.Message }); }
    }

    [HttpGet("personroleassignments/validitypreview")]
    [ResourcePermission(PersonPermissions.Read)]
    public async Task<IActionResult> AssignmentValidityPreview([FromQuery] string structureType, [FromQuery] Guid structureId,
        [FromQuery] Guid agileRoleId, [FromQuery] DateTimeOffset? validFrom, [FromQuery] DateTimeOffset? validTo,
        CancellationToken ct)
    {
        if (_permissions is not null)
        {
            var type = AgileStructureKinds.Normalize(structureType);
            var grants = await _permissions.ReadCurrentAsync(ct);
            if (!grants.Contains(ResourcePermissionCatalog.Key(nameof(Person), "AssignAgileRoleIn" + type), StringComparer.Ordinal)
                && !grants.Contains(ResourcePermissionCatalog.Key(nameof(Person), "ExtendAgileAssignmentIn" + type), StringComparer.Ordinal))
                return Forbid();
        }
        if (!validFrom.HasValue) return BadRequest(new { error = "La fecha y hora de inicio son obligatorias." });
        var declared = new AgileValidityPeriod(validFrom, validTo);
        if (!declared.HasOverlap) return BadRequest(new { error = "La fecha y hora de fin deben ser posteriores al inicio." });
        var (context, structureInactive) = await _service.GetAssignmentContextValidityAsync(structureType, structureId, agileRoleId, ct);
        var effective = context?.Intersect(declared);
        return Ok(new { effectiveValidity = effective, isClipped = effective.HasValue && effective.Value != declared, structureInactive });
    }

    [HttpPost("personroleassignments/accountpreview")]
    [SATAxis.Api.Middleware.CancellableQuery]
    [ResourcePermission(PersonPermissions.Read)]
    public async Task<IActionResult> PreviewAgileAssignmentAccounts([FromBody] SavePersonAgileRoleAssignmentRequest request, CancellationToken ct)
    {
        try { return Ok(await _service.PreviewAgileAssignmentAccountsAsync(request, ct)); }
        catch (ArgumentException exception) { return BadRequest(new { error = exception.Message }); }
        catch (InvalidOperationException exception) { return BadRequest(new { error = exception.Message }); }
    }

    [HttpPost("personroleassignments")]
    [ResourcePermission(PersonPermissions.Read)]
    public async Task<ActionResult<PersonAgileRoleAssignmentItem>> CreatePersonAgileRoleAssignment(
        [FromBody] SavePersonAgileRoleAssignmentRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var result = await _service.CreatePersonAgileRoleAssignmentAsync(request, cancellationToken);
            await PublishListCompositionAsync(ModelActionExecutionPolicies.PersonAgileRoleAssignmentEntityType, result.Id);
            return Ok(result);
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (ValidationException exception) { return BadRequest(new { error = exception.Message }); }
    }

    [HttpPost("personroleassignments/{id}/close")]
    [ResourcePermission(PersonPermissions.Read)]
    public Task<IActionResult> CloseAssignment(Guid id, [FromBody] AgileAssignmentPlanRequest request, CancellationToken ct)
        => AssignmentPlan(id, AgileAssignmentPlanOperations.Close, request, ct);

    [HttpPost("personroleassignments/{id}/cancelclosure")]
    [ResourcePermission(PersonPermissions.Read)]
    public Task<IActionResult> CancelAssignmentClosure(Guid id, [FromBody] AgileAssignmentPlanRequest request, CancellationToken ct)
        => AssignmentPlan(id, AgileAssignmentPlanOperations.CancelClosure, request, ct);

    [HttpPost("personroleassignments/{id}/cancel")]
    [ResourcePermission(PersonPermissions.Read)]
    public Task<IActionResult> CancelFutureAssignment(Guid id, [FromBody] AgileAssignmentPlanRequest request, CancellationToken ct)
        => AssignmentPlan(id, AgileAssignmentPlanOperations.CancelFuture, request, ct);

    [HttpPost("personroleassignments/{id}/editvalidity/accountpreview")]
    [ResourcePermission(PersonPermissions.Read)]
    public async Task<IActionResult> PreviewAssignmentValidityAccounts(Guid id, [FromBody] AgileAssignmentPlanRequest request, CancellationToken ct)
    {
        try
        {
            var result = await _service.PreviewAssignmentValidityAccountsAsync(id, request, ct);
            return StatusCode((int)result.Status, result.Value);
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (PersonFunctionConflictException exception) { return Conflict(new { error = exception.Message }); }
        catch (ValidationException exception) { return BadRequest(new { error = exception.Message }); }
    }

    [HttpPost("personroleassignments/{id}/editvalidity")]
    [ResourcePermission(PersonPermissions.Read)]
    public Task<IActionResult> EditAssignmentValidity(Guid id, [FromBody] AgileAssignmentPlanRequest request, CancellationToken ct)
        => AssignmentPlan(id, AgileAssignmentPlanOperations.EditValidity, request, ct);

    private async Task<IActionResult> AssignmentPlan(Guid id, string operation, AgileAssignmentPlanRequest request, CancellationToken ct)
    {
        try
        {
            var result = await _service.PlanAssignmentAsync(id, operation, request, ct);
            if ((int)result.Status < 400)
                await PublishRowChangedAsync(ModelActionExecutionPolicies.PersonAgileRoleAssignmentEntityType, id);
            return StatusCode((int)result.Status, result.Value);
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (PersonFunctionConflictException exception) { return Conflict(new { error = exception.Message }); }
        catch (ValidationException exception) { return BadRequest(new { error = exception.Message }); }
    }

    [HttpDelete("personroleassignments/{id}")]
    [ResourcePermission(PersonPermissions.Read)]
    public async Task<IActionResult> RemovePersonAgileRoleAssignment(
        Guid id,
        [FromQuery] string? reason,
        CancellationToken cancellationToken,
        [FromQuery] string? rowVersion = null
    )
    {
        try
        {
            await _service.RemovePersonAgileRoleAssignmentAsync(id, reason, cancellationToken, rowVersion);
            await PublishListCompositionAsync(ModelActionExecutionPolicies.PersonAgileRoleAssignmentEntityType, id);
            return Ok(new { removalRequested = true, id, queued = true });
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (ValidationException exception) { return BadRequest(new { error = exception.Message }); }
    }

    private Task RequireStructureAsync(string kind, CancellationToken ct, string operation = "Read")
    {
        var resource = "Agile" + NormalizeStructureRoute(kind);
        return _permissions?.RequireAsync([ResourcePermissionCatalog.Key(resource, "Read"),
            ResourcePermissionCatalog.Key(resource, operation)], ct) ?? Task.CompletedTask;
    }

    private static string NormalizeStructureRoute(
        string kind
    )
    {
        return kind.ToLowerInvariant() switch
        {
            "tribes" => AgileStructureKinds.Tribe,
            "squads" => AgileStructureKinds.Squad,
            "chapters" => AgileStructureKinds.Chapter,
            "guilds" => AgileStructureKinds.Guild,
            _ => throw new InvalidOperationException("Tipo de estructura Agile inválido.")
        };
    }

    private Task PublishRowChangedAsync(string entityType, Guid entityId) =>
        _realtime?.PublishRowChangedAsync(entityType, entityId) ?? Task.CompletedTask;

    private Task PublishListCompositionAsync(string entityType, Guid? entityId = null) =>
        _realtime?.PublishListCompositionAsync(entityType, entityId) ?? Task.CompletedTask;
}
