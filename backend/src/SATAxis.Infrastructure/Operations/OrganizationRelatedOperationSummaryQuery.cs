using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Relaciones concretas de los catálogos formales y Agile; no recorre descendientes ni Cuentas.</summary>
internal static partial class OrganizationRelatedOperationSummaryQuery
{
    internal static bool Supports(string entityType) => entityType is nameof(Company) or nameof(OrganizationUnit)
        or nameof(OrganizationUnitType) or nameof(Position) or nameof(LaborRole) or nameof(CostCenter)
        or nameof(BusinessProcess) or nameof(AgileTribe) or nameof(AgileSquad) or nameof(AgileChapter)
        or nameof(AgileGuild) or nameof(AgileRole) or nameof(AgileStructureRoleConfiguration);

    internal static async Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> LoadAsync(
        SataxisDbContext db, string ownerType, IReadOnlyDictionary<long, Guid> owners, CancellationToken ct)
    {
        if (owners.Count == 0 || !Supports(ownerType) || ownerType is nameof(Company) or nameof(OrganizationUnitType) or nameof(CostCenter))
            return new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>();
        var ids = owners.Keys.ToArray();
        var subjects = new List<RelatedOperationSubject>();
        await AddFormalAsync(db, ownerType, ids, subjects, ct);
        await AddAgileAsync(db, ownerType, ids, subjects, ct);
        await AddProposalsAsync(db, ownerType, owners, subjects, ct);
        return await RelatedOperationSummaryQuery.LoadAsync(db, ownerType, subjects, ct);
    }

    internal static async Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> VisibleAsync(
        SataxisDbContext db, string ownerType, IReadOnlyDictionary<long, Guid> owners,
        IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> own, CancellationToken ct)
    {
        var related = await LoadAsync(db, ownerType, owners, ct);
        return owners.Keys.ToDictionary(id => id,
            id => RelatedOperationSummaryQuery.Combine(own.GetValueOrDefault(id) ?? [], related.GetValueOrDefault(id)));
    }

    private static async Task AddFormalAsync(SataxisDbContext db, string ownerType, long[] owners,
        List<RelatedOperationSubject> subjects, CancellationToken ct)
    {
        if (ownerType is nameof(OrganizationUnit) or nameof(Position))
        {
            var pairs = db.OrganizationUnitPositions.IgnoreQueryFilters().AsNoTracking();
            if (ownerType == nameof(OrganizationUnit)) pairs = pairs.Where(pair => owners.Contains(pair.OrganizationUnitId));
            if (ownerType == nameof(Position)) pairs = pairs.Where(pair => owners.Contains(pair.PositionId));
            if (ownerType != nameof(LaborRole))
            {
                subjects.AddRange(await (from pair in pairs
                    join position in db.Positions.IgnoreQueryFilters() on pair.PositionId equals position.Id
                    join unit in db.OrganizationUnits.IgnoreQueryFilters() on pair.OrganizationUnitId equals unit.Id
                    select new RelatedOperationSubject(ownerType == nameof(Position) ? pair.PositionId : pair.OrganizationUnitId,
                        nameof(OrganizationUnitPosition), pair.Id, pair.PublicId, "Posición en Unidad",
                        "Posición " + position.Name + " · Unidad " + unit.Name)).ToArrayAsync(ct));

            }

            var contextual = from link in db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().AsNoTracking()
                join pair in pairs on link.OrganizationUnitPositionId equals pair.Id
                join role in db.LaborRoles.IgnoreQueryFilters() on link.LaborRoleId equals role.Id
                select new { link.Id, link.LaborRoleId, pair.PositionId, pair.OrganizationUnitId, role.Name };
            if (ownerType == nameof(LaborRole)) contextual = contextual.Where(link => owners.Contains(link.LaborRoleId));
            subjects.AddRange(await contextual.Select(link => new RelatedOperationSubject(
                ownerType == nameof(LaborRole) ? link.LaborRoleId : ownerType == nameof(Position) ? link.PositionId : link.OrganizationUnitId,
                nameof(OrganizationUnitPositionLaborRole), link.Id, null, "Rol laboral contextual", "Rol laboral " + link.Name)).ToArrayAsync(ct));
        }
        if (ownerType == nameof(Position))
        {
            var links = db.PositionLaborRoles.IgnoreQueryFilters().AsNoTracking()
                .Where(link => ownerType == nameof(Position) ? owners.Contains(link.PositionId) : owners.Contains(link.LaborRoleId));
            subjects.AddRange(await (from link in links
                join role in db.LaborRoles.IgnoreQueryFilters() on link.LaborRoleId equals role.Id
                join position in db.Positions.IgnoreQueryFilters() on link.PositionId equals position.Id
                select new RelatedOperationSubject(ownerType == nameof(Position) ? link.PositionId : link.LaborRoleId,
                    nameof(PositionLaborRole), link.Id, link.PublicId, "Rol laboral de Posición",
                    "Rol laboral " + role.Name + " · Posición " + position.Name)).ToArrayAsync(ct));
        }
        if (ownerType == nameof(LaborRole))
        {
            subjects.AddRange(await (from link in db.LaborRoleTechnicalRoleRequirements.IgnoreQueryFilters().AsNoTracking()
                join role in db.TechnicalRoles.IgnoreQueryFilters() on link.TechnicalRoleId equals role.Id
                where owners.Contains(link.LaborRoleId)
                select new RelatedOperationSubject(link.LaborRoleId, nameof(LaborRoleTechnicalRoleRequirement), link.Id,
                    null, "Rol técnico", "Rol técnico " + role.Name)).ToArrayAsync(ct));
            subjects.AddRange(await (from link in db.LaborRoleTechnicalPermissionRequirements.IgnoreQueryFilters().AsNoTracking()
                join permission in db.TechnicalPermissions.IgnoreQueryFilters() on link.TechnicalPermissionId equals permission.Id
                where owners.Contains(link.LaborRoleId)
                select new RelatedOperationSubject(link.LaborRoleId, nameof(LaborRoleTechnicalPermissionRequirement), link.Id,
                    null, "Permiso técnico", "Permiso técnico " + permission.Name)).ToArrayAsync(ct));
        }
        if (ownerType == nameof(BusinessProcess))
        {
            subjects.AddRange(await (from link in db.BusinessApplicationBusinessProcesses.IgnoreQueryFilters().AsNoTracking()
                join application in db.BusinessApplications.IgnoreQueryFilters() on link.BusinessApplicationId equals application.Id
                where owners.Contains(link.BusinessProcessId)
                select new RelatedOperationSubject(link.BusinessProcessId, nameof(BusinessApplicationBusinessProcess), link.Id,
                    null, "Aplicación", "Aplicación " + application.Name)).ToArrayAsync(ct));
            subjects.AddRange(await (from link in db.AgileTribeBusinessProcesses.IgnoreQueryFilters().AsNoTracking()
                join tribe in db.AgileTribes.IgnoreQueryFilters() on link.AgileTribeId equals tribe.Id
                where owners.Contains(link.BusinessProcessId)
                select new RelatedOperationSubject(link.BusinessProcessId, nameof(AgileTribeBusinessProcess), link.Id,
                    null, "Tribe", "Tribe " + tribe.Name)).ToArrayAsync(ct));
        }
    }
}
