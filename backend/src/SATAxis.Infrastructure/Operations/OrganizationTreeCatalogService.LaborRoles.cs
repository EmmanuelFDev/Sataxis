using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class OrganizationTreeCatalogService
{
    public async Task<PagedResult<OrganizationLaborRoleTableItem>> LaborRolesAsync(
        OrganizationCatalogTableRequest request, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var assignments = await AssignmentsAsync(request, now, cancellationToken);
        var query = LaborRolesQuery(assignments, now);
        if (request.EntityId.HasValue) query = query.Where(row => row.Definition.PublicId == request.EntityId);
        if (request.Source is not null) query = query.Where(row => row.Source == request.Source);
        var search = request.Search?.Trim();
        if (!string.IsNullOrEmpty(search)) query = SqlServerTextSearch.WhereContains(query, search, db.Database.IsSqlServer(),
            row => row.Definition.Name,
            row => row.Definition.Code,
            row => row.Definition.Description);
        if (!string.IsNullOrEmpty(request.Status)) query = query.Where(row => row.Definition.Status == request.Status);
        var total = await query.CountAsync(cancellationToken);
        Expression<Func<LaborRoleRow, string>> key = request.SortBy?.ToLowerInvariant() switch {
            "criticality" => row => row.Definition.Criticality == "High" ? "Alta"
                : row.Definition.Criticality == "Low" ? "Baja" : row.Definition.Criticality == "Critical" ? "Crítica"
                : row.Definition.Criticality == "None" ? "Ninguna" : "Media",
            "status" => row => row.Definition.Status == "Active" ? "Activo" : "Inactivo",
            "source" => row => row.Source,
            _ => row => row.Definition.Name.Trim(),
        };
        var ordered = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase)
            ? query.OrderByDescending(key) : query.OrderBy(key);
        var (page, size) = Paging(request);
        var rows = await ordered.ThenBy(row => row.Definition.Code).ThenBy(row => row.Definition.Id)
            .ThenBy(row => row.Source).Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);
        var definitions = (await boundary.ToResponsesAsync(rows.Select(row => row.Definition).DistinctBy(role => role.Id).ToArray(), cancellationToken))
            .ToDictionary(role => role.Id);
        return new(rows.Select(row => new OrganizationLaborRoleTableItem(definitions[row.Definition.PublicId], row.Source)).ToArray(), total, page, size);
    }

    private IQueryable<LaborRoleRow> LaborRolesQuery(IQueryable<PersonOrganizationalAssignment> assignments, DateTimeOffset now)
    {
        var pairs = db.OrganizationUnitPositions.Where(pair => assignments.Any(assignment => assignment.OrganizationUnitPositionId == pair.Id));
        var positionIds = pairs.Select(pair => pair.PositionId);
        var pairIds = pairs.Select(pair => pair.Id);
        var personIds = assignments.Select(assignment => assignment.PersonId);
        var general = db.PositionLaborRoles.AsNoTracking().Where(link => !link.IsDeleted
            && positionIds.Contains(link.PositionId) && (link.Status == "" || link.Status == "Active" || link.Status == "Activo"))
            .Select(link => new { Id = link.LaborRoleId, Source = "Posición" });
        var contextual = db.OrganizationUnitPositionLaborRoles.AsNoTracking().Where(link => !link.IsDeleted
            && pairIds.Contains(link.OrganizationUnitPositionId) && (link.Status == "" || link.Status == "Active" || link.Status == "Activo")
            && (!link.ValidFrom.HasValue || link.ValidFrom <= now) && (!link.ValidTo.HasValue || link.ValidTo >= now))
            .Select(link => new { Id = link.LaborRoleId, Source = "Unidad y posición" });
        var additional = db.PersonAdditionalLaborRoleAssignments.AsNoTracking().Where(link => !link.IsDeleted
            && personIds.Contains(link.PersonId) && (link.Status == "" || link.Status == "Active" || link.Status == "Activo")
            && (!link.ValidFrom.HasValue || link.ValidFrom <= now) && (!link.ValidTo.HasValue || link.ValidTo >= now))
            .Select(link => new { Id = link.LaborRoleId, Source = "Asignación explícita" });
        var origins = general.Union(contextual).Union(additional);
        return from origin in origins
                    join role in db.LaborRoles.AsNoTracking().OperationallyEffective() on origin.Id equals role.Id
                    select new LaborRoleRow { Definition = role, Source = origin.Source };
    }

    private sealed class LaborRoleRow
    {
        public LaborRole Definition { get; init; } = null!;
        public string Source { get; init; } = "";
    }
}
