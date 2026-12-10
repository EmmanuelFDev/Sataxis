using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

internal static partial class AccessRemediationRequesterResolver
{
    // Una fuente de asignación puede terminar por el límite de un Rol o de su contexto.
    // Conservar al autor de ese límite, no atribuirlo al creador de la asignación.
    private static async Task<(bool Found, long? Requester)> BoundaryRequesterAsync(SataxisDbContext db,
        long personId, ExpiringSource source, long sourceId, CancellationToken ct)
    {
        if (!source.End.HasValue || source.Type is not (nameof(PersonOrganizationalAssignment)
            or nameof(PersonAdditionalLaborRoleAssignment) or nameof(PersonAgileRoleAssignment))) return (false, null);
        var end = source.End.Value;
        var calculation = await new EffectiveAccessCalculationService(db).CalculateAsync(personId, end.AddTicks(-1), ct);
        if (calculation is null) return (false, null);
        var target = source.RoleId.HasValue ? calculation.Roles.FirstOrDefault(x => x.AccessId == source.RoleId)
            : calculation.Permissions.FirstOrDefault(x => x.AccessId == source.PermissionId);
        target ??= source.RequestedRoleId.HasValue ? calculation.Roles.FirstOrDefault(x => x.AccessId == source.RequestedRoleId) : null;
        var origins = target?.ExpectedOrigins.Where(x => x.ValidTo == end
            && (x.PersonAdditionalLaborRoleAssignmentId ?? x.PersonAgileRoleAssignmentId ?? x.PersonOrganizationalAssignmentId ?? x.SourceId) == sourceId).ToArray() ?? [];
        if (origins.Length == 0) return (false, null);
        var organizational = origins.Where(x => x.PersonOrganizationalAssignmentId.HasValue).Select(x => x.PersonOrganizationalAssignmentId!.Value).Distinct().ToArray();
        var additional = origins.Where(x => x.PersonAdditionalLaborRoleAssignmentId.HasValue).Select(x => x.PersonAdditionalLaborRoleAssignmentId!.Value).Distinct().ToArray();
        var agile = origins.Where(x => x.PersonAgileRoleAssignmentId.HasValue).Select(x => x.PersonAgileRoleAssignmentId!.Value).Distinct().ToArray();
        var roles = origins.Where(x => x.AgileRoleId.HasValue).Select(x => x.AgileRoleId!.Value).Distinct().ToArray();
        var configurations = origins.Where(x => x.AgileStructureRoleConfigurationId.HasValue).Select(x => x.AgileStructureRoleConfigurationId!.Value).Distinct().ToArray();
        var pairs = origins.Where(x => x.OrganizationUnitPositionId.HasValue).Select(x => x.OrganizationUnitPositionId!.Value).Distinct().ToArray();
        var laborRoles = origins.Where(x => x.LaborRoleId.HasValue).Select(x => x.LaborRoleId!.Value).Distinct().ToArray();
        var tribes = origins.Where(x => x.StructureType == "Tribe" && x.StructureId.HasValue).Select(x => x.StructureId!.Value).Distinct().ToArray();
        var squads = origins.Where(x => x.StructureType == "Squad" && x.StructureId.HasValue).Select(x => x.StructureId!.Value).Distinct().ToArray();
        var dates = new List<BoundarySource>();
        if (organizational.Length + additional.Length > 0)
            dates.AddRange(await DateSourcesAsync<PersonOrganizationalAssignment>(db, x => x.ValidTo == end && (organizational.Contains(x.Id)
                || db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().Any(a => additional.Contains(a.Id) && a.PersonOrganizationalAssignmentId == x.Id)), ct));
        if (additional.Length > 0) dates.AddRange(await DateSourcesAsync<PersonAdditionalLaborRoleAssignment>(db, x => additional.Contains(x.Id) && x.ValidTo == end, ct));
        if (agile.Length > 0) dates.AddRange(await DateSourcesAsync<PersonAgileRoleAssignment>(db, x => agile.Contains(x.Id) && x.EndDate == end, ct));
        if (roles.Length + agile.Length > 0)
            dates.AddRange(await DateSourcesAsync<AgileRole>(db, x => x.ValidTo == end && (roles.Contains(x.Id)
                || db.PersonAgileRoleAssignments.IgnoreQueryFilters().Any(a => agile.Contains(a.Id) && a.AgileRoleId == x.Id)), ct));
        if (configurations.Length > 0) dates.AddRange(await DateSourcesAsync<AgileStructureRoleConfiguration>(db, x => configurations.Contains(x.Id) && x.ValidTo == end, ct));
        if (pairs.Length > 0 && laborRoles.Length > 0)
            dates.AddRange(await DateSourcesAsync<OrganizationUnitPositionLaborRole>(db, x => pairs.Contains(x.OrganizationUnitPositionId) && laborRoles.Contains(x.LaborRoleId) && x.ValidTo == end, ct));
        if (squads.Length > 0) dates.AddRange(await DateSourcesAsync<AgileSquad>(db, x => squads.Contains(x.Id) && x.EndDate == end, ct));
        if (tribes.Length + squads.Length > 0)
            dates.AddRange(await DateSourcesAsync<AgileTribe>(db, x => x.EndDate == end && (tribes.Contains(x.Id)
                || db.AgileSquads.IgnoreQueryFilters().Any(s => squads.Contains(s.Id) && s.TribeId == x.Id)), ct));
        if (dates.Count == 0) return (false, null);
        var keys = dates.Select(x => (x.Type, x.Id)).ToHashSet();
        var types = dates.Select(x => x.Type).Distinct().ToArray(); var ids = dates.Select(x => x.Id).Distinct().ToArray();
        var snapshots = await db.AccessChangeEntitySnapshots.AsNoTracking().IgnoreQueryFilters()
            .Where(x => types.Contains(x.EntityType) && ids.Contains(x.EntityId) && x.AppliedAt != null && x.RevertedAt == null)
            .OrderByDescending(x => x.AppliedAt).ThenByDescending(x => x.Id).ToArrayAsync(ct);
        foreach (var snapshot in snapshots)
        {
            if (!keys.Contains((snapshot.EntityType, snapshot.EntityId))) continue;
            if (!TemporalValidityAuthorization.TryEnd(snapshot.AfterJson, out var after) || after != end) continue;
            if (TemporalValidityAuthorization.TryEnd(snapshot.BeforeJson, out var before) && before == after) continue;
            return (true, await RegisteredRequesterAsync(db, snapshot.ExecutionQueueItemId, ct));
        }
        foreach (var date in dates.OrderByDescending(x => x.CreatedAt))
            if (await SourceRequesterAsync(db, date.Type, date.Id, end, ct) is long requester) return (true, requester);
        return (false, null);
    }

    private static Task<List<BoundarySource>> DateSourcesAsync<TEntity>(SataxisDbContext db,
        Expression<Func<TEntity, bool>> predicate, CancellationToken ct) where TEntity : BaseEntity
        => db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters().Where(predicate)
            .Select(x => new BoundarySource(typeof(TEntity).Name, x.Id, x.CreatedAt)).ToListAsync(ct);

    private sealed record BoundarySource(string Type, long Id, DateTimeOffset CreatedAt);
}
