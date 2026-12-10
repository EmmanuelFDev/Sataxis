using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class OrganizationTreeCatalogService
{
    public async Task<PagedResult<OrganizationPositionTableItem>> PositionsAsync(
        OrganizationCatalogTableRequest request, CancellationToken cancellationToken)
    {
        var assignments = await AssignmentsAsync(request, DateTimeOffset.UtcNow, cancellationToken);
        var query = PositionsQuery(assignments);
        if (request.EntityId.HasValue) query = query.Where(row => row.Definition.PublicId == request.EntityId);
        var search = request.Search?.Trim();
        if (!string.IsNullOrEmpty(search)) query = SqlServerTextSearch.WhereContains(query, search, db.Database.IsSqlServer(),
            row => row.Definition.Name,
            row => row.Definition.Code,
            row => row.Definition.Description);
        if (!string.IsNullOrEmpty(request.Status)) query = query.Where(row => row.Definition.Status == request.Status);
        var total = await query.CountAsync(cancellationToken);
        Expression<Func<PositionRow, string>> key = request.SortBy?.ToLowerInvariant() switch {
            "criticality" => row => row.Definition.Criticality == "High" ? "Alta"
                : row.Definition.Criticality == "Low" ? "Baja" : row.Definition.Criticality == "Critical" ? "Crítica"
                : row.Definition.Criticality == "None" ? "Ninguna" : "Media",
            "status" => row => row.Definition.Status == "Active" ? "Activo" : "Inactivo",
            _ => row => row.Definition.Name.Trim(),
        };
        var descending = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        var ordered = string.Equals(request.SortBy, "persons", StringComparison.OrdinalIgnoreCase)
            ? descending ? query.OrderByDescending(row => row.Persons) : query.OrderBy(row => row.Persons)
            : descending ? query.OrderByDescending(key) : query.OrderBy(key);
        var (page, size) = Paging(request);
        var rows = await ordered.ThenBy(row => row.Definition.Code).ThenBy(row => row.Definition.Id)
            .Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);
        var definitions = (await boundary.ToResponsesAsync(rows.Select(row => row.Definition).ToArray(), cancellationToken))
            .ToDictionary(position => position.Id);
        var items = rows.Select(row => new OrganizationPositionTableItem(definitions[row.Definition.PublicId],
            row.Persons)).ToArray();
        return new(items, total, page, size);
    }

    private IQueryable<PositionRow> PositionsQuery(IQueryable<PersonOrganizationalAssignment> assignments)
    {
        var occupants = from assignment in assignments
                        join pair in db.OrganizationUnitPositions.AsNoTracking()
                            on assignment.OrganizationUnitPositionId equals pair.Id
                        select new { assignment.PersonId, pair.PositionId };
        return from position in db.Positions.AsNoTracking()
                    where occupants.Any(occupant => occupant.PositionId == position.Id)
                    select new PositionRow {
                        Definition = position,
                        Persons = occupants.Where(occupant => occupant.PositionId == position.Id)
                            .Select(occupant => occupant.PersonId).Distinct().Count(),
                    };
    }

    private sealed class PositionRow
    {
        public Position Definition { get; init; } = null!;
        public int Persons { get; init; }
    }
}
