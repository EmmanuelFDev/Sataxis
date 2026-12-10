using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

internal sealed partial class FormalAssignmentReconciliationCheckpointService
{
    internal async Task<PolicyAccessReconciliationScope> ForPositionChangeAsync(long? personId, long positionId,
        string payloadJson, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        using var before = JsonDocument.Parse(payload.RootElement.GetProperty("beforeJson").GetString()!);
        using var after = JsonDocument.Parse(payload.RootElement.GetProperty("afterJson").GetString()!);
        var oldRoles = Effective(before.RootElement) ? PublicRoles(before.RootElement) : [];
        var newRoles = Effective(after.RootElement) ? PublicRoles(after.RootElement) : [];
        var allIds = oldRoles.Union(newRoles).ToArray();
        var roles = await db.LaborRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => allIds.Contains(x.PublicId) && !x.IsDeleted)
            .Select(x => new { x.Id, x.PublicId, x.Status }).ToArrayAsync(ct);
        if (roles.Length != allIds.Length)
            throw new InvalidOperationException("No se pudieron resolver los Roles Laborales de la propuesta de Posición.");
        var general = await ForChangedRolesAsync(roles.Where(x => x.Status == LaborRoleQueries.OperationalStatus && oldRoles.Contains(x.PublicId)).Select(x => x.Id).ToArray(),
            roles.Where(x => x.Status == LaborRoleQueries.OperationalStatus && newRoles.Contains(x.PublicId)).Select(x => x.Id).ToArray(), ct);
        if (Effective(before.RootElement) == Effective(after.RootElement)) return general;

        PolicyAccessReconciliationScope auxiliary;
        if (personId.HasValue)
        {
            var logical = await new PolicyAccessReconciliationScopeService(db).ForFormalStateChangeAsync(personId.Value,
                nameof(Position), positionId, ct, includeGeneralRoles: false);
            auxiliary = await new PolicyAccessReconciliationScopeMaterializer(db).MaterializeAsync(logical, ct);
        }
        else
        {
            // El estado de Posición afecta también a los Roles contextuales, aunque todavía no tengan Personas.
            var now = DateTimeOffset.UtcNow;
            var contextual = await (from link in db.OrganizationUnitPositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
                join pair in db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters() on link.OrganizationUnitPositionId equals pair.Id
                join unit in db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters() on pair.OrganizationUnitId equals unit.Id
                join role in db.LaborRoles.AsNoTracking().IgnoreQueryFilters().OperationallyEffective() on link.LaborRoleId equals role.Id
                where pair.PositionId == positionId && !pair.IsDeleted && !unit.IsDeleted
                    && (unit.Status == "Active" || unit.Status == "Activo" || unit.Status == "") && !link.IsDeleted
                    && (link.Status == "Active" || link.Status == "Activo" || link.Status == "")
                    && (!link.ValidTo.HasValue || link.ValidTo > now)
                select role.Id).Distinct().ToArrayAsync(ct);
            var additional = await (from link in db.PersonAdditionalLaborRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                join assignment in db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters() on link.PersonOrganizationalAssignmentId equals (long?)assignment.Id
                join pair in db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters() on assignment.OrganizationUnitPositionId equals pair.Id
                join role in db.LaborRoles.AsNoTracking().IgnoreQueryFilters().OperationallyEffective() on link.LaborRoleId equals role.Id
                where pair.PositionId == positionId && !pair.IsDeleted && !assignment.IsDeleted && !link.IsDeleted
                    && (link.Status == "Active" || link.Status == "Activo" || link.Status == "")
                    && (!link.ValidTo.HasValue || link.ValidTo > now)
                select role.Id).Distinct().ToArrayAsync(ct);
            // La programación conocida fija un límite de destinos; cada Persona usa sólo sus fuentes efectivas al aplicar.
            auxiliary = await ForChangedRolesAsync([], contextual.Union(additional).ToArray(), ct);
        }
        var grantRoles = general.GrantTechnicalRoleIds!.Union(Effective(after.RootElement) ? auxiliary.TechnicalRoleIds : []).ToArray();
        var grantPermissions = general.GrantTechnicalPermissionIds!.Union(Effective(after.RootElement) ? auxiliary.TechnicalPermissionIds : []).ToArray();
        var revokeRoles = general.RemovedTechnicalRoleIds!.Union(Effective(before.RootElement) ? auxiliary.TechnicalRoleIds : []).ToArray();
        var revokePermissions = general.RemovedTechnicalPermissionIds!.Union(Effective(before.RootElement) ? auxiliary.TechnicalPermissionIds : []).ToArray();
        return WithDirections(new([], grantRoles.Union(revokeRoles).ToArray(), grantPermissions.Union(revokePermissions).ToArray()),
            new([], grantRoles, grantPermissions), new([], revokeRoles, revokePermissions));
    }
}
