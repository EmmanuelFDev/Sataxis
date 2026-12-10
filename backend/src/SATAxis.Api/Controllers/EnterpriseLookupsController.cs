using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Common;
using SATAxis.Application.Lookups;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/enterpriselookups")]
[Authorize]
public sealed class EnterpriseLookupsController : ControllerBase
{
    private readonly IEnterpriseLookupService _lookups;
    private readonly IResourcePermissionEvaluator? _permissions;
    public EnterpriseLookupsController(
        IEnterpriseLookupService lookups,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _lookups = lookups;
        _permissions = permissions;
    }

    [HttpGet("{kind}")]
    public async Task<ActionResult<PagedResult<EnterpriseLookupItem>>> Search(
        string kind,
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 30,
        [FromQuery] Guid? technicalPlatformId = null,
        [FromQuery] Guid? businessApplicationId = null,
        CancellationToken cancellationToken = default
    )
    {
        await RequireLookupAsync(kind, cancellationToken);
        return Ok(await _lookups.SearchByPublicIdsAsync(
               kind,
               search,
               page,
               pageSize,
               cancellationToken: cancellationToken,
               technicalPlatformId: technicalPlatformId,
               businessApplicationId: businessApplicationId));
    }

    [HttpPost("{kind}/byids")]
    [SATAxis.Api.Middleware.CancellableQuery]
    public async Task<ActionResult<IReadOnlyList<EnterpriseLookupItem>>> ByIds(
        string kind,
        [FromBody] IReadOnlyList<Guid>? ids,
        CancellationToken cancellationToken
    )
    {
        await RequireLookupAsync(kind, cancellationToken);
        return Ok(await _lookups.GetByPublicIdsAsync(kind, ids ?? Array.Empty<Guid>(), cancellationToken));
    }
    private async Task RequireLookupAsync(string kind, CancellationToken ct)
    {
        if (_permissions is null) return;
        var keys = EnterpriseLookupKind.Normalize(kind) switch
        {
            "companies" => new[] { CompanyPermissions.Read },
            "persons" => [PersonPermissions.Read],
            "accounts" => [AccountPermissions.Read],
            "organization-units" => [OrganizationUnitPermissions.Read],
            "costcenters" => [CostCenterPermissions.Read],
            "positions" => [PositionPermissions.Read],
            "laborroles" => [LaborRolePermissions.Read],
            "roles" => [TechnicalRolePermissions.Read],
            "permissions" => [TechnicalPermissionPermissions.Read],
            "technicalaccessresources" => [TechnicalRolePermissions.Read, TechnicalPermissionPermissions.Read],
            "technicalplatforms" => [TechnicalPlatformPermissions.Read],
            "applications" => [BusinessApplicationPermissions.Read],
            "connectors" => [ConnectorPermissions.Read],
            "agile-tribes" => [AgileTribePermissions.Read],
            "agile-squads" => [AgileSquadPermissions.Read],
            "agile-chapters" => [AgileChapterPermissions.Read],
            "agile-guilds" => [AgileGuildPermissions.Read],
            "agile-roles" => [AgileRolePermissions.Read],
            _ => []
        };
        if (keys.Length > 0) await _permissions.RequireAsync(keys, ct);
    }
}
