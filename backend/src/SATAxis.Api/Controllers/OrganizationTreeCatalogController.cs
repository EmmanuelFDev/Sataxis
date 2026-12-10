using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Authorize]
[ResourcePermission(OrganizationUnitPermissions.Read)]
[Route("api/organizationtree")]
public sealed class OrganizationTreeCatalogController(IOrganizationTreeCatalogService catalog, SATAxis.Application.Agile.IAgileEnterpriseService agile) : ControllerBase
{
    [HttpGet("counts")]
    public async Task<IActionResult> Counts(
        [FromServices] IResourcePermissionEvaluator permissions,
        [FromQuery(Name = "filter.organizationScopeType")] string? type,
        [FromQuery(Name = "filter.organizationScopeId")] Guid id,
        [FromQuery(Name = "filter.organizationScopeIncludeDescendants")] bool includeDescendants = true,
        CancellationToken cancellationToken = default)
    {
        var grants = (await permissions.ReadCurrentAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        return Ok(await catalog.CountsAsync(new(type, id) { IncludeDescendants = includeDescendants },
            grants, cancellationToken));
    }

    [HttpGet("positions")]
    [ResourcePermission(PositionPermissions.Read)]
    public async Task<IActionResult> Positions(
        [FromQuery(Name = "filter.organizationScopeType")] string? type,
        [FromQuery(Name = "filter.organizationScopeId")] Guid id,
        [FromQuery(Name = "filter.organizationScopeIncludeDescendants")] bool includeDescendants = true,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 10, [FromQuery] string? search = null,
        [FromQuery(Name = "filter.status")] string? status = null,
        [FromQuery] string? sortBy = null, [FromQuery] string? sortDir = null,
        [FromQuery(Name = "filter.entityId")] Guid? entityId = null, CancellationToken cancellationToken = default)
        => Ok(await catalog.PositionsAsync(new(type, id, page, pageSize, search, status, sortBy, sortDir) { EntityId = entityId, IncludeDescendants = includeDescendants }, cancellationToken));

    [HttpGet("laborroles")]
    [ResourcePermission(LaborRolePermissions.Read)]
    public async Task<IActionResult> LaborRoles(
        [FromQuery(Name = "filter.organizationScopeType")] string? type,
        [FromQuery(Name = "filter.organizationScopeId")] Guid id,
        [FromQuery(Name = "filter.organizationScopeIncludeDescendants")] bool includeDescendants = true,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 10, [FromQuery] string? search = null,
        [FromQuery(Name = "filter.status")] string? status = null,
        [FromQuery] string? sortBy = null, [FromQuery] string? sortDir = null,
        [FromQuery(Name = "filter.entityId")] Guid? entityId = null,
        [FromQuery(Name = "filter.source")] string? source = null, CancellationToken cancellationToken = default)
        => Ok(await catalog.LaborRolesAsync(new(type, id, page, pageSize, search, status, sortBy, sortDir) { EntityId = entityId, Source = source, IncludeDescendants = includeDescendants }, cancellationToken));

    [HttpGet("technicalroles")]
    [ResourcePermission(TechnicalRolePermissions.Read)]
    public async Task<IActionResult> TechnicalRoles(
        [FromQuery(Name = "filter.organizationScopeType")] string? type,
        [FromQuery(Name = "filter.organizationScopeId")] Guid id,
        [FromQuery(Name = "filter.organizationScopeIncludeDescendants")] bool includeDescendants = true,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] string? search = null,
        [FromQuery(Name = "filter.status")] string? status = null,
        [FromQuery] string? sortBy = null, [FromQuery] string? sortDir = null,
        [FromQuery(Name = "filter.entityId")] Guid? entityId = null,
        [FromQuery(Name = "filter.source")] string? source = null, CancellationToken cancellationToken = default)
        => Ok(await catalog.TechnicalAccessAsync(true, new(type, id, page, pageSize, search, status, sortBy, sortDir) { EntityId = entityId, Source = source, IncludeDescendants = includeDescendants }, cancellationToken));

    [HttpGet("technicalpermissions")]
    [ResourcePermission(TechnicalPermissionPermissions.Read)]
    public async Task<IActionResult> TechnicalPermissions(
        [FromQuery(Name = "filter.organizationScopeType")] string? type,
        [FromQuery(Name = "filter.organizationScopeId")] Guid id,
        [FromQuery(Name = "filter.organizationScopeIncludeDescendants")] bool includeDescendants = true,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] string? search = null,
        [FromQuery(Name = "filter.status")] string? status = null,
        [FromQuery] string? sortBy = null, [FromQuery] string? sortDir = null,
        [FromQuery(Name = "filter.entityId")] Guid? entityId = null,
        [FromQuery(Name = "filter.source")] string? source = null, CancellationToken cancellationToken = default)
        => Ok(await catalog.TechnicalAccessAsync(false, new(type, id, page, pageSize, search, status, sortBy, sortDir) { EntityId = entityId, Source = source, IncludeDescendants = includeDescendants }, cancellationToken));
    [HttpGet("agileassignments")]
    [ResourcePermission(PersonPermissions.Read)]
    public async Task<IActionResult> AgileAssignments(
        [FromQuery(Name = "filter.organizationScopeType")] string? type,
        [FromQuery(Name = "filter.organizationScopeId")] Guid id,
        [FromQuery(Name = "filter.organizationScopeIncludeDescendants")] bool includeDescendants = true,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null, [FromQuery] string? sortDir = null,
        [FromQuery(Name = "filter.entityId")] Guid? entityId = null, CancellationToken cancellationToken = default)
        => Ok(await agile.SearchOrganizationAssignmentsAsync(
            new(type, id, page, pageSize, search, null, sortBy, sortDir) { EntityId = entityId, IncludeDescendants = includeDescendants }, cancellationToken));
}
