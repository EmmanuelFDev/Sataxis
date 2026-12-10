using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.LaborRoles;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/technicalaccesscatalog")]
[Authorize]
public sealed class TechnicalAccessCatalogController : ControllerBase
{
    private readonly ITechnicalAccessCatalogService _catalog;

    public TechnicalAccessCatalogController(
        ITechnicalAccessCatalogService catalog
    )
    {
        _catalog = catalog;
    }

    [HttpGet("technicalroles")]
    [HttpPost("technicalroles")]
    [ResourcePermission(TechnicalRolePermissions.Read)]
    [SATAxis.Api.Middleware.CancellableQuery]
    public Task<TechnicalAccessCatalogPage> TechnicalRoles(
        [FromQuery] string? search,
        [FromQuery] Guid? businessApplicationId,
        [FromQuery] Guid? connectorId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 40,
        CancellationToken cancellationToken = default,
        [FromQuery] bool includeInactive = false,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] Guid[]? selectedIds = null,
        [FromQuery] Guid? receivingTechnicalRoleId = null,
        [FromQuery] Guid? technicalPlatformId = null,
        [FromQuery] string? connectorType = null,
        [FromQuery] string? minimumCriticality = null,
        [FromQuery] bool matchDeclaredRoleScope = false
    )
    {
        return _catalog.SearchTechnicalRolesAsync(
            search, businessApplicationId, connectorId, page, pageSize, cancellationToken, includeInactive,
            sortBy, sortDir, selectedIds, receivingTechnicalRoleId,
            new TechnicalAccessCatalogScope(technicalPlatformId, connectorType, minimumCriticality, matchDeclaredRoleScope));
    }

    [HttpGet("technicalpermissions")]
    [HttpPost("technicalpermissions")]
    [ResourcePermission(TechnicalPermissionPermissions.Read)]
    [SATAxis.Api.Middleware.CancellableQuery]
    public Task<TechnicalAccessCatalogPage> TechnicalPermissions(
        [FromQuery] string? search,
        [FromQuery] Guid? businessApplicationId,
        [FromQuery] Guid? connectorId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 40,
        CancellationToken cancellationToken = default,
        [FromQuery] bool includeInactive = false,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] Guid[]? selectedIds = null,
        [FromQuery] string? technicalAction = null,
        [FromQuery] Guid? technicalPlatformId = null,
        [FromQuery] string? connectorType = null,
        [FromQuery] string? minimumCriticality = null
    )
    {
        return _catalog.SearchTechnicalPermissionsAsync(
               search, businessApplicationId, connectorId, page, pageSize, cancellationToken, includeInactive, sortBy, sortDir, selectedIds, technicalAction,
               new TechnicalAccessCatalogScope(technicalPlatformId, connectorType, minimumCriticality));
    }

    [HttpGet("technicalroles/table")]
    [ResourcePermission(TechnicalRolePermissions.Read)]
    public Task<TechnicalAccessTablePage> TechnicalRolesTable(
        [FromQuery] string? search, [FromQuery] Guid? businessApplicationId,
        [FromQuery] Guid? connectorId, [FromQuery] int page = 1, [FromQuery] int pageSize = 40,
        CancellationToken cancellationToken = default, [FromQuery] bool includeInactive = true,
        [FromQuery] string? sortBy = null, [FromQuery] string? sortDir = null,
        [FromQuery] string? status = null)
        => _catalog.SearchTableAsync(true, search, businessApplicationId, connectorId, page, pageSize,
            cancellationToken, includeInactive, sortBy, sortDir, status);

    [HttpGet("technicalpermissions/table")]
    [ResourcePermission(TechnicalPermissionPermissions.Read)]
    public Task<TechnicalAccessTablePage> TechnicalPermissionsTable(
        [FromQuery] string? search, [FromQuery] Guid? businessApplicationId,
        [FromQuery] Guid? connectorId, [FromQuery] int page = 1, [FromQuery] int pageSize = 40,
        CancellationToken cancellationToken = default, [FromQuery] bool includeInactive = true,
        [FromQuery] string? sortBy = null, [FromQuery] string? sortDir = null,
        [FromQuery] string? status = null)
        => _catalog.SearchTableAsync(false, search, businessApplicationId, connectorId, page, pageSize,
            cancellationToken, includeInactive, sortBy, sortDir, status);

    [HttpGet("scopes")]
    [ResourcePermission(TechnicalRolePermissions.Read, TechnicalPermissionPermissions.Read)]
    public Task<IReadOnlyList<TechnicalAccessScopeOption>> Scopes(
        CancellationToken cancellationToken = default
    )
    {
        return _catalog.GetScopesAsync(cancellationToken);
    }

    [HttpGet("technicalroles/byids")]
    [ResourcePermission(TechnicalRolePermissions.Read)]
    public Task<IReadOnlyList<TechnicalAccessCatalogItem>> TechnicalRolesByIds(
        [FromQuery] string? ids,
        CancellationToken cancellationToken = default
    )
    {
        return _catalog.GetTechnicalRolesByPublicIdsAsync(ParseIds(ids), cancellationToken, includeInactive: true);
    }

    [HttpGet("technicalpermissions/byids")]
    [ResourcePermission(TechnicalPermissionPermissions.Read)]
    public Task<IReadOnlyList<TechnicalAccessCatalogItem>> TechnicalPermissionsByIds(
        [FromQuery] string? ids,
        CancellationToken cancellationToken = default
    )
    {
        return _catalog.GetTechnicalPermissionsByPublicIdsAsync(ParseIds(ids), cancellationToken, includeInactive: true);
    }

    private static Guid[] ParseIds(
        string? ids
    )
    {
        return (ids ?? string.Empty)
               .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
               .Select(value => Guid.TryParse(value, out var id) ? id : Guid.Empty)
               .Where(id => id != Guid.Empty)
               .Distinct()
               .ToArray();
    }

}
