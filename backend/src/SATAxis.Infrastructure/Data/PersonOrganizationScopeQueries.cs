using Microsoft.EntityFrameworkCore;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Data;

public static class PersonOrganizationScopeQueries
{
    public const string TypeFilterName = "organizationScopeType";
    public const string IdFilterName = "organizationScopeId";
    public const string IncludeDescendantsFilterName = "organizationScopeIncludeDescendants";

    public static bool IsScopeFilter(string name) =>
        string.Equals(name, TypeFilterName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, IdFilterName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, IncludeDescendantsFilterName, StringComparison.OrdinalIgnoreCase);

    public static async Task<IQueryable<Person>> ApplyAsync(
        IQueryable<Person> people,
        SataxisDbContext db,
        IReadOnlyDictionary<string, string> filters,
        DateTimeOffset instant,
        CancellationToken cancellationToken)
    {
        var unitIds = await ResolveUnitIdsQueryAsync(db, filters, cancellationToken);
        if (unitIds is null) return people;
        var matchingPersonIds =
            from assignment in db.PersonOrganizationalAssignments.AsNoTracking().OperationallyEffectiveAt(db, instant)
            join pair in db.OrganizationUnitPositions.AsNoTracking() on assignment.OrganizationUnitPositionId equals pair.Id
            join unit in db.OrganizationUnits.AsNoTracking() on pair.OrganizationUnitId equals unit.Id
            join unitType in db.OrganizationUnitTypes.AsNoTracking() on unit.OrganizationUnitTypeId equals unitType.Id
            where unitIds.Contains(unit.Id) && !unitType.IsDeleted
            select assignment.PersonId;
        return people.Where(person => !person.IsDeleted && matchingPersonIds.Contains(person.Id));
    }

    public static async Task<long[]?> ResolveUnitIdsAsync(
        SataxisDbContext db,
        IReadOnlyDictionary<string, string> filters,
        CancellationToken cancellationToken)
    {
        var query = await ResolveUnitIdsQueryAsync(db, filters, cancellationToken);
        return query is null ? null : await query.ToArrayAsync(cancellationToken);
    }

    // El alcance sigue siendo una subconsulta al filtrar Personas, Cuentas y
    // asignaciones. No es necesario transportar sus IDs completos a .NET.
    public static async Task<IQueryable<long>?> ResolveUnitIdsQueryAsync(
        SataxisDbContext db,
        IReadOnlyDictionary<string, string> filters,
        CancellationToken cancellationToken)
    {
        var scopeFilters = filters.Where(filter => IsScopeFilter(filter.Key)).ToArray();
        if (scopeFilters.Length == 0) return null;

        var type = scopeFilters.FirstOrDefault(filter =>
            string.Equals(filter.Key, TypeFilterName, StringComparison.OrdinalIgnoreCase)).Value;
        var rawId = scopeFilters.FirstOrDefault(filter =>
            string.Equals(filter.Key, IdFilterName, StringComparison.OrdinalIgnoreCase)).Value;
        var rawIncludeDescendants = scopeFilters.FirstOrDefault(filter =>
            string.Equals(filter.Key, IncludeDescendantsFilterName, StringComparison.OrdinalIgnoreCase)).Value;
        if (rawIncludeDescendants is not null && !bool.TryParse(rawIncludeDescendants, out _))
        {
            throw DynamicEntityQueryException.BadRequest("ORGANIZATION_SCOPE_INVALID",
                "El indicador de unidades descendientes debe ser verdadero o falso.",
                $"filter.{IncludeDescendantsFilterName}");
        }
        var includeDescendants = rawIncludeDescendants is null || bool.Parse(rawIncludeDescendants);
        if (!string.Equals(type, "company", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(type, "organizationUnit", StringComparison.OrdinalIgnoreCase))
        {
            throw DynamicEntityQueryException.BadRequest("ORGANIZATION_SCOPE_INVALID",
                "El alcance organizativo debe indicar company u organizationUnit y un identificador público.",
                $"filter.{TypeFilterName}");
        }
        if (!Guid.TryParse(rawId, out var publicId) || publicId == Guid.Empty)
        {
            throw DynamicEntityQueryException.BadRequest("PUBLIC_IDENTIFIER_INVALID",
                "El alcance organizativo debe recibir un identificador público válido.",
                $"filter.{IdFilterName}");
        }

        IQueryable<long> unitIds;
        if (string.Equals(type, "company", StringComparison.OrdinalIgnoreCase))
        {
            unitIds = (
                from unit in db.OrganizationUnits.AsNoTracking()
                join company in db.Companies.AsNoTracking() on unit.CompanyId equals company.Id
                where !unit.IsDeleted && !company.IsDeleted && company.PublicId == publicId
                select unit.Id
            );
        }
        else
        {
            if (!includeDescendants)
            {
                return db.OrganizationUnits.AsNoTracking()
                    .Where(unit => !unit.IsDeleted && unit.PublicId == publicId)
                    .Select(unit => unit.Id);
            }
            if (db.Database.IsSqlServer())
                return OrganizationUnitDescendantSql.MatchingIds(db,publicId);
            var units = await db.OrganizationUnits.AsNoTracking()
                .Where(unit => !unit.IsDeleted)
                .Select(unit => new { unit.Id, unit.PublicId, unit.ParentOrganizationUnitId })
                .ToListAsync(cancellationToken);
            var root = units.FirstOrDefault(unit => unit.PublicId == publicId);
            if (root is null) return db.OrganizationUnits.Where(unit => false).Select(unit => unit.Id);

            var children = units.Where(unit => unit.ParentOrganizationUnitId.HasValue)
                .ToLookup(unit => unit.ParentOrganizationUnitId!.Value, unit => unit.Id);
            var visited = new HashSet<long>();
            var pending = new Queue<long>();
            pending.Enqueue(root.Id);
            while (pending.TryDequeue(out var unitId))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!visited.Add(unitId)) continue;
                foreach (var child in children[unitId]) pending.Enqueue(child);
            }
            var visitedIds = visited.ToArray();
            unitIds = db.OrganizationUnits.Where(unit => visitedIds.Contains(unit.Id)).Select(unit => unit.Id);
        }

        return unitIds;
    }
}
