using Microsoft.AspNetCore.Authorization;
using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SATAxis.Application.Common;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Application.LaborRoles;
using SATAxis.Domain.Entities;
using SATAxis.Api.Services;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/agile")]
[Authorize]
[ResourcePermission(AgileRolePermissions.Read)]
public sealed class AgileGovernanceController : ControllerBase
{
    private readonly IAgileGovernanceStore _agile;
    private readonly IAgileEnterpriseService _enterprise;
    private readonly IAccessImpactService _impact;
    private readonly ITechnicalAccessCatalogService _technicalCatalog;
    private readonly IAccessCatalogPublicBoundaryService _accessCatalogBoundary;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly GovernedOperationsRealtimeNotifier? _realtime;

    public AgileGovernanceController(
        IAgileGovernanceStore agile,
        IAgileEnterpriseService enterprise,
        IAccessImpactService impact,
        ITechnicalAccessCatalogService technicalCatalog,
        IAccessCatalogPublicBoundaryService accessCatalogBoundary,
        IOptions<JsonOptions>? jsonOptions = null,
        GovernedOperationsRealtimeNotifier? realtime = null
    )
    {
        _agile = agile;
        _enterprise = enterprise;
        _impact = impact;
        _technicalCatalog = technicalCatalog;
        _accessCatalogBoundary = accessCatalogBoundary;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new(JsonSerializerDefaults.Web);
        _realtime = realtime;
    }

    [HttpGet("dashboard")]
    [ResourcePermission(AgileTribePermissions.Read)]
    [ResourcePermission(AgileSquadPermissions.Read)]
    [ResourcePermission(AgileChapterPermissions.Read)]
    [ResourcePermission(AgileGuildPermissions.Read)]
    public async Task<IActionResult> Dashboard(
        CancellationToken cancellationToken
    )
    {
        var counters = await _agile.GetDashboardCountersAsync(cancellationToken);
        var cards = new[]
        {
            new { code = "tribes", title = "Tribes activas", value = counters.ActiveTribes },
            new { code = "squads", title = "Squads activos", value = counters.ActiveSquads },
            new { code = "personroleassignments", title = "Identidades asignadas", value = counters.AssignedPeople },
            new { code = "derived", title = "Accesos derivados", value = counters.DerivedPermissions },
            new { code = "unexpected", title = "Fuera de lo esperado", value = counters.UnexpectedPermissions },
            new { code = "sod", title = "Conflictos SoD por Tribe", value = counters.SoDConflicts }
        };
        var riskByTribe = await _agile.QueryAsync(AgileReadModel.RiskByTribe, cancellationToken: cancellationToken);

        return Ok(new
        {
            title = "Organización ágil",
            conceptualPhrase = "La organización ágil explica accesos derivados por Tribes, Squads, Chapters, Guilds y Roles Agile, sin reemplazar la posición laboral ni el organigrama formal.",
            cards,
            riskByTribe,
            dimensions = new[] { "Puesto funcional", "Rol organizacional", "Rol en Tribe", "Rol en Squad", "Rol técnico", "Permiso", "Certificación" }
        });
    }

    [HttpGet("catalog")]
    [ResourcePermission(PersonPermissions.Read)]
    [ResourcePermission(OrganizationUnitPermissions.Read)]
    [ResourcePermission(OrganizationUnitTypePermissions.Read)]
    [ResourcePermission(PositionPermissions.Read)]
    [ResourcePermission(CostCenterPermissions.Read)]
    [ResourcePermission(LaborRolePermissions.Read)]
    [ResourcePermission(TechnicalPlatformPermissions.Read)]
    [ResourcePermission(BusinessApplicationPermissions.Read)]
    [ResourcePermission(TechnicalRolePermissions.Read)]
    [ResourcePermission(TechnicalPermissionPermissions.Read)]
    [ResourcePermission(ConnectorPermissions.Read)]
    [ResourcePermission(AgileTribePermissions.Read)]
    [ResourcePermission(AgileSquadPermissions.Read)]
    [ResourcePermission(AgileChapterPermissions.Read)]
    [ResourcePermission(AgileGuildPermissions.Read)]
    public async Task<IActionResult> Catalog(
        CancellationToken cancellationToken
    )
    {
        return Ok(await _agile.GetCatalogAsync(cancellationToken));
    }

    [HttpGet("roles/{id}")]
    public async Task<IActionResult> Role(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var model = await BuildRoleModelAsync(id, cancellationToken);
        return model is null
            ? NotFound(new { error = "No se encontró el Rol Agile." })
            : Ok(model);
    }


    [HttpGet("roles/{id}/model")]
    public async Task<ActionResult<AgileRoleModelReadModel>> RoleModel(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var model = await BuildRoleModelAsync(id, cancellationToken);
        return model is null
            ? NotFound(new { error = "No se encontró el Rol Agile." })
            : Ok(model);
    }

    [HttpPost("roles/model")]
    [ResourcePermission(AgileRolePermissions.Create)]
    public async Task<ActionResult<AgileRoleModelReadModel>> CreateRoleModel(
        [FromBody] SaveAgileRoleModelRequest request,
        CancellationToken cancellationToken
    )
    {
        var result = await _enterprise.SaveRoleModelAsync(null, request, cancellationToken);
        await PublishListCompositionAsync(result.Id);
        return Ok(result);
    }

    [HttpPut("roles/{id}/model")]
    [ResourcePermission(AgileRolePermissions.Create, AgileRolePermissions.UpdateAttributes, AgileRolePermissions.Activate, AgileRolePermissions.Deactivate)]
    public async Task<ActionResult<AgileRoleModelReadModel>> UpdateRoleModel(
        Guid id,
        [FromBody] PutAgileRoleRequest request,
        CancellationToken cancellationToken
    )
    {
        var current = await BuildRoleModelAsync(id, cancellationToken);
        if (current is null) return NotFound();
        try
        {
            Validator.ValidateObject(request, new ValidationContext(request), true);
            var result = await _enterprise.SaveRoleModelAsync(id, request.ToSaveRequest(current.Code), cancellationToken);
            await PublishRowChangedAsync(id);
            return Ok(result);
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (ValidationException exception) { return BadRequest(new { error = exception.Message }); }
    }

    [HttpPatch("roles/{id}/model")]
    [ResourcePermission(AgileRolePermissions.Create, AgileRolePermissions.UpdateAttributes, AgileRolePermissions.Activate, AgileRolePermissions.Deactivate)]
    public async Task<ActionResult<AgileRoleModelReadModel>> PatchRoleModel(Guid id, [FromBody] PatchRequest<PutAgileRoleRequest> request, CancellationToken cancellationToken)
    {
        var current = await BuildRoleModelAsync(id, cancellationToken);
        if (current is null) return NotFound();
        try
        {
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), Convert.FromBase64String(current.RowVersion));
            return await UpdateRoleModel(id, PartialUpdateContract<PutAgileRoleRequest>.Apply(PutAgileRoleRequest.From(current), request, _jsonOptions), cancellationToken);
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (Exception exception) when (exception is ValidationException or JsonException)
        { return BadRequest(new { error = "El cambio contiene un valor no admitido por el contrato de actualización." }); }
    }

    [HttpDelete("roles/{id}/model")]
    [ResourcePermission(AgileRolePermissions.Delete)]
    public async Task<IActionResult> DeleteRoleModel(
        Guid id,
        [FromQuery] string? reason,
        CancellationToken cancellationToken
    )
    {
        await _enterprise.DeleteRoleModelAsync(id, reason, cancellationToken);
        await PublishListCompositionAsync(id);
        return Accepted();
    }

    [HttpGet("compatibleroles")]
    public async Task<IActionResult> CompatibleRoles(
        [FromQuery] string structureType,
        [FromQuery] string? structureCode,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(structureType))
        {
            return BadRequest(new { error = "Seleccione el tipo de asignación." });
        }
        var normalizedType = structureType.Trim();
        var normalizedCode = structureCode?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedCode))
        {
            return BadRequest(new { error = "Seleccione la estructura concreta." });
        }
        var items = await _agile.QueryAsync(
            AgileReadModel.CompatibleRoles,
            new Dictionary<string, object?>
            {
                ["@structureType"] = normalizedType,
                ["@structureCode"] = normalizedCode
            },
            cancellationToken);
        return Ok(new { total = items.Count, items });
    }

    [HttpGet("certificationview")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    [ResourcePermission(PersonPermissions.Read)]
    [ResourcePermission(OrganizationUnitPermissions.Read)]
    [ResourcePermission(PositionPermissions.Read)]
    [ResourcePermission(AgileTribePermissions.Read)]
    [ResourcePermission(AgileSquadPermissions.Read)]
    [ResourcePermission(AgileChapterPermissions.Read)]
    [ResourcePermission(AgileGuildPermissions.Read)]
    public async Task<IActionResult> CertificationView(
        CancellationToken cancellationToken
    )
    {
        var people = await _agile.QueryAsync(AgileReadModel.CertificationView, cancellationToken: cancellationToken);
        return Ok(new
        {
            campaign = "Certificación de accesos ágiles",
            certificationCriteria = new[] { "Tribe", "Squad", "Chapter", "Rol ágil", "Tribe owner", "Responsable funcional", "Responsable de producto", "Líder técnico" },
            availableActions = new[] { "Aprobar acceso", "Revocar acceso", "Solicitar justificación", "Marcar como excepción", "Derivar a responsable funcional", "Derivar a responsable de Tribe" },
            people,
            total = people.Count
        });
    }

    [HttpGet("lookups")]
    [ResourcePermission(AgileTribePermissions.Read)]
    [ResourcePermission(AgileSquadPermissions.Read)]
    [ResourcePermission(AgileChapterPermissions.Read)]
    [ResourcePermission(AgileGuildPermissions.Read)]
    public async Task<IActionResult> Lookups(
        CancellationToken cancellationToken
    )
    {
        return Ok(await _agile.GetLookupsAsync(cancellationToken));
    }

    [HttpPost("personroleassignments/{id}/impact")]
    [ResourcePermission(PersonPermissions.Read)]
    [ResourcePermission(PersonPermissions.SynchronizeAccess)]
    public async Task<IActionResult> ImpactAssignment(
        [FromRoute] Guid id,
        [FromBody] AgileAssignmentAccessImpactRequest? request,
        CancellationToken cancellationToken
    )
    {
        var internalId = await _enterprise.ResolvePersonAgileRoleAssignmentInternalIdAsync(id, cancellationToken);
        if (!internalId.HasValue)
        {
            return NotFound();
        }
        var result = await _impact.ApplyPersonAgileRoleAssignmentByInternalIdAsync(
            internalId.Value,
            (request ?? new AgileAssignmentAccessImpactRequest()).ToCommand(),
            cancellationToken);
        return result is null ? NotFound() : Ok(await _accessCatalogBoundary.ToResponseAsync(result, cancellationToken));
    }


    private async Task<AgileRoleModelReadModel?> BuildRoleModelAsync(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var internalId = await _enterprise.ResolveAgileRoleInternalIdAsync(id, cancellationToken);
        if (!internalId.HasValue)
        {
            return null;
        }
        var rows = await _agile.QueryAsync(
            AgileReadModel.RoleDetail,
            new Dictionary<string, object?> { ["@id"] = internalId.Value },
            cancellationToken);
        if (rows.Count == 0)
        {
            return null;
        }
        var row = rows[0];
        var roleIds = ParseIdList(row.TryGetValue("TechnicalRoleInternalIds", out var roleValue) ? roleValue : null);
        var permissionIds = ParseIdList(row.TryGetValue("TechnicalPermissionInternalIds", out var permissionValue) ? permissionValue : null);
        var roles = await _technicalCatalog.GetTechnicalRolesByInternalIdsAsync(roleIds, cancellationToken);
        var permissions = await _technicalCatalog.GetTechnicalPermissionsByInternalIdsAsync(permissionIds, cancellationToken);

        var operationState = await _enterprise.GetAgileRoleOperationStateAsync(id, cancellationToken);
        return new AgileRoleModelReadModel(
            id,
            Convert.ToString(row["Code"]) ?? string.Empty,
            Convert.ToString(row["Name"]) ?? string.Empty,
            Convert.ToString(row.TryGetValue("Description", out var description) ? description : null) ?? string.Empty,
            Convert.ToString(row.TryGetValue("Status", out var status) ? status : null) ?? "Activo",
            ToDateTimeOffset(row.TryGetValue("ValidFrom", out var validFrom) ? validFrom : null),
            ToDateTimeOffset(row.TryGetValue("ValidTo", out var validTo) ? validTo : null),
            row.TryGetValue("AssignmentCount", out var assignments) ? Convert.ToInt32(assignments) : 0,
            roles,
            permissions,
            internalId.Value)
        {
            RowVersion = Convert.ToBase64String((byte[])row["RowVersion"]!),
            GovernedOperations = operationState?.GovernedOperations ?? [],
            PendingOperations = operationState?.PendingOperations ?? []
        };
    }

    private static long[] ParseIdList(
        object? value
    )
    {
        return Convert.ToString(value)?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
               .Select(item => long.TryParse(item, out var id) ? id : 0)
               .Where(id => id > 0)
               .Distinct()
               .ToArray() ?? Array.Empty<long>();
    }

    private static DateTimeOffset? ToDateTimeOffset(
        object? value
    )
    {
        if (value is null || value is DBNull)
        {
            return null;
        }
        if (value is DateTimeOffset offset)
        {
            return offset;
        }
        if (value is DateTime dateTime)
        {
            return new DateTimeOffset(dateTime);
        }
        return DateTimeOffset.TryParse(Convert.ToString(value), out var parsed) ? parsed : null;
    }

    private async Task<IActionResult> ListAsync(
        AgileReadModel model,
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken
    )
    {
        page = page <= 0 ? 1 : page;
        pageSize = Math.Clamp(pageSize, 10, 200);
        var source = await _agile.QueryAsync(model, cancellationToken: cancellationToken);
        var term = search?.Trim();
        IReadOnlyList<IReadOnlyDictionary<string, object?>> filtered = string.IsNullOrWhiteSpace(term)
            ? source
            : source.Where(item => MatchesSearch(item, term)).ToList();
        var total = filtered.Count;
        var items = filtered.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return Ok(new { total, page, pageSize, items, data = items });
    }

    private static bool MatchesSearch(
        IReadOnlyDictionary<string, object?> row,
        string term
    )
    {
        foreach (var key in new[] { "Name", "Code", "Description", "TribeName" })
        {
            if (!row.TryGetValue(key, out var value) || value is null)
            {
                continue;
            }
            if (AccentInsensitiveText.Contains(Convert.ToString(value), term))
            {
                return true;
            }
        }
        return false;
    }

    private static string RequiredText(
        IReadOnlyDictionary<string, object?> source,
        string key,
        string label
    )
    {
        var value = Text(source, key);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"{label} es obligatorio.");
        }
        return value.Trim();
    }

    private static string? Text(
        IReadOnlyDictionary<string, object?> source,
        string key
    )
    {
        foreach (var item in source)
        {
            if (!string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var value = item.Value?.ToString();
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
        return null;
    }

    private static long LongValue(
        IReadOnlyDictionary<string, object?> source,
        string key
    )
    {
        foreach (var item in source)
        {
            if (!string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (item.Value is null || item.Value is DBNull)
            {
                return 0L;
            }
            return long.TryParse(Convert.ToString(item.Value), out var value) ? value : 0L;
        }
        return 0L;
    }

    private Task PublishRowChangedAsync(Guid entityId) =>
        _realtime?.PublishRowChangedAsync(ModelActionExecutionPolicies.AgileRoleEntityType, entityId)
        ?? Task.CompletedTask;

    private Task PublishListCompositionAsync(Guid? entityId = null) =>
        _realtime?.PublishListCompositionAsync(ModelActionExecutionPolicies.AgileRoleEntityType, entityId)
        ?? Task.CompletedTask;
}
