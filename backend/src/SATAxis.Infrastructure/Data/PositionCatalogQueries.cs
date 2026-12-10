using Microsoft.EntityFrameworkCore;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Data;

public static class PositionCatalogQueries
{
    public const string LaborRoleFilterName = "laborRoleId";
    public const string OrganizationUnitFilterName = "organizationUnitId";

    public static bool IsPositionFilter(string name) =>
        string.Equals(name, LaborRoleFilterName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, OrganizationUnitFilterName, StringComparison.OrdinalIgnoreCase);

    public static IQueryable<Position> Apply(
        IQueryable<Position> positions,
        SataxisDbContext db,
        IReadOnlyDictionary<string, string> filters)
    {
        var laborRoleFilter = filters.FirstOrDefault(filter =>
            string.Equals(filter.Key, LaborRoleFilterName, StringComparison.OrdinalIgnoreCase)).Value;
        if (!string.IsNullOrWhiteSpace(laborRoleFilter))
        {
            var laborRolePublicId = ParsePublicId(laborRoleFilter, LaborRoleFilterName);
            var matchingPositionIds =
                from link in db.PositionLaborRoles.AsNoTracking()
                join laborRole in db.LaborRoles.AsNoTracking() on link.LaborRoleId equals laborRole.Id
                where !link.IsDeleted
                    && link.Status == "Active"
                    && !laborRole.IsDeleted
                    && laborRole.PublicId == laborRolePublicId
                select link.PositionId;
            positions = positions.Where(position => matchingPositionIds.Contains(position.Id));
        }

        var organizationUnitFilter = filters.FirstOrDefault(filter =>
            string.Equals(filter.Key, OrganizationUnitFilterName, StringComparison.OrdinalIgnoreCase)).Value;
        if (!string.IsNullOrWhiteSpace(organizationUnitFilter))
        {
            var organizationUnitPublicId = ParsePublicId(organizationUnitFilter, OrganizationUnitFilterName);
            var matchingPositionIds =
                from pair in db.OrganizationUnitPositions.AsNoTracking()
                join unit in db.OrganizationUnits.AsNoTracking() on pair.OrganizationUnitId equals unit.Id
                where !pair.IsDeleted
                    && !unit.IsDeleted
                    && unit.PublicId == organizationUnitPublicId
                select pair.PositionId;
            positions = positions.Where(position => matchingPositionIds.Contains(position.Id));
        }

        return positions;
    }

    private static Guid ParsePublicId(string rawValue, string filterName)
    {
        if (Guid.TryParse(rawValue, out var publicId) && publicId != Guid.Empty) return publicId;
        throw DynamicEntityQueryException.BadRequest(
            "PUBLIC_IDENTIFIER_INVALID",
            $"El filtro '{filterName}' debe recibir un identificador público válido.",
            $"filter.{filterName}");
    }
}
