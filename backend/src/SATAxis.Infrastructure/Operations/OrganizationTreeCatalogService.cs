using Microsoft.EntityFrameworkCore;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class OrganizationTreeCatalogService(
    SataxisDbContext db,
    IRelationshipPublicBoundaryService boundary,
    ITechnicalAccessCatalogService technicalCatalog,
    SATAxis.Application.Agile.IAgileEnterpriseService agile,
    IEffectiveAccessCalculationService effectiveAccess) : IOrganizationTreeCatalogService
{
    private async Task<IQueryable<PersonOrganizationalAssignment>> AssignmentsAsync(
        OrganizationCatalogTableRequest request, DateTimeOffset instant, CancellationToken cancellationToken)
    {
        var units = await PersonOrganizationScopeQueries.ResolveUnitIdsQueryAsync(db,
            new Dictionary<string, string> {
                [PersonOrganizationScopeQueries.TypeFilterName] = request.ScopeType ?? "",
                [PersonOrganizationScopeQueries.IdFilterName] = request.ScopeId.ToString(),
                [PersonOrganizationScopeQueries.IncludeDescendantsFilterName] = request.IncludeDescendants.ToString(),
            }, cancellationToken) ?? db.OrganizationUnits.Where(unit => false).Select(unit => unit.Id);
        return db.PersonOrganizationalAssignments.AsNoTracking().OperationallyEffectiveAt(db, instant)
            .Where(assignment => db.OrganizationUnitPositions.Any(pair => pair.Id == assignment.OrganizationUnitPositionId
                && units.Contains(pair.OrganizationUnitId)
                && db.OrganizationUnits.Any(unit => unit.Id == pair.OrganizationUnitId
                    && db.OrganizationUnitTypes.Any(type => type.Id == unit.OrganizationUnitTypeId && !type.IsDeleted))));
    }

    private static (int Page, int Size) Paging(OrganizationCatalogTableRequest request)
        => (Math.Max(1, request.Page), request.PageSize is > 0 and <= 1000 ? request.PageSize : 10);
}
