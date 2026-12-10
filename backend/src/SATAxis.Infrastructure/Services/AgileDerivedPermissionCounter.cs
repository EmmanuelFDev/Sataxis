using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

internal static class AgileDerivedPermissionCounter
{
    internal static async Task<int> CountAsync(
        SataxisDbContext db, long personId, long assignmentId, CancellationToken cancellationToken)
    {
        var counts = await ReadCountsAsync(db, personId, cancellationToken);
        return counts.GetValueOrDefault(assignmentId.ToString(CultureInfo.InvariantCulture));
    }

    internal static async Task RefreshPersonAsync(
        SataxisDbContext db, long personId, CancellationToken cancellationToken)
    {
        var counts = await ReadCountsAsync(db, personId, cancellationToken);
        var assignments = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.PersonId == personId)
            .ToListAsync(cancellationToken);
        foreach (var assignment in assignments)
        {
            var count = counts.GetValueOrDefault(assignment.Id.ToString(CultureInfo.InvariantCulture));
            assignment.DerivedTechnicalPermissionCount = count;
        }
        // EF conserva la RowVersion actual para los siguientes pasos del mismo contexto.
        await db.SaveChangesAsync(cancellationToken);
    }

    private static async Task<Dictionary<string, int>> ReadCountsAsync(
        SataxisDbContext db, long personId, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var permissions = await (
            from source in db.AccountTechnicalPermissionAssignmentSources.AsNoTracking().IgnoreQueryFilters()
            join access in db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
                on source.AccountTechnicalPermissionAssignmentId equals access.Id
            join account in db.Accounts.AsNoTracking().IgnoreQueryFilters() on access.AccountId equals account.Id
            where !source.IsDeleted && !access.IsDeleted && !account.IsDeleted && account.PersonId == personId
                  && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                  && source.SourceType == TechnicalAccessAssignmentSourceTypes.PersonAgileRoleAssignment
                  && source.Status == TechnicalAccessAssignmentSourceStatuses.Active
                  && source.ClosedAt == null && source.ValidFrom <= now
                  && (!source.ValidUntil.HasValue || source.ValidUntil > now)
            select new { source.SourceReference, access.TechnicalPermissionId })
            .Distinct().ToListAsync(cancellationToken);
        // Un permiso puede llegar por varias rutas o Cuentas. El contador no mide tareas
        // nuevas ni afirma que AD haya confirmado su presencia.
        return permissions.GroupBy(x => x.SourceReference)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
    }
}
