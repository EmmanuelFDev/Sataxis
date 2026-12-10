using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

internal static class AccessExclusionRules
{
    internal const string CancelReason = "Se canceló la asignación antes de su inicio efectivo.";

    // Se ejecuta bajo la transacción del cambio o la reconciliación. La lectura por fecha
    // también aplica las preparaciones si el Worker todavía no alcanzó el inicio.
    internal static async Task ConsolidateAsync(SataxisDbContext db, long person, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await db.PersonAccessExclusions.AsTracking().Where(r => r.PersonId == person && !r.IsDeleted).ToListAsync(ct);
        if (!rows.Any(r => r.PendingPositionAssignmentId.HasValue || r.PendingAgileAssignmentId.HasValue)) return;
        var formal = rows.Select(r => r.PendingPositionAssignmentId).OfType<long>().ToArray();
        var agile = rows.Select(r => r.PendingAgileAssignmentId).OfType<long>().ToArray();
        var positions = await db.PersonOrganizationalAssignments.AsNoTracking()
            .Where(a => !a.IsDeleted && a.PersonId == person && formal.Contains(a.Id) && a.ValidFrom <= now)
            .Select(a => a.Id).ToListAsync(ct);
        var structures = agile.Length == 0 ? [] : await AgileEffectiveAssignmentQuery.At(db, now)
            .Where(a => a.PersonId == person && agile.Contains(a.Id)).Select(a => a.Id).ToListAsync(ct);
        var ready = rows.Where(r => r.PendingPositionAssignmentId is long pos && positions.Contains(pos)
                || r.PendingAgileAssignmentId is long assignment && structures.Contains(assignment))
            .OrderBy(r => r.CreatedAt).ToArray();
        if (ready.Length == 0) return;
        foreach (var row in ready)
        {
            if (row.WithdrawsId is long withdrawn)
            {
                var previous = rows.SingleOrDefault(r => r.Id == withdrawn);
                if (previous != null)
                {
                    previous.IsDeleted = true;
                    previous.RemovalReason = row.Reason;
                }
                row.IsDeleted = true;
                row.RemovalReason = "Retiro aplicado al inicio efectivo de la asignación.";
            }
            else if (rows.Any(r => !r.IsDeleted && r.Id != row.Id && r.PendingAgileAssignmentId == null
                && r.PendingPositionAssignmentId == null && Operations.ExclusionKey.Of(r) == Operations.ExclusionKey.Of(row)
                && r.LaborRoleId == row.LaborRoleId && r.TechnicalRoleId == row.TechnicalRoleId
                && r.TechnicalPermissionId == row.TechnicalPermissionId))
            {
                row.IsDeleted = true;
                row.RemovalReason = "La exclusión ya estaba aplicada.";
            }
            row.PendingAgileAssignmentId = row.PendingPositionAssignmentId = row.WithdrawsId = null;
        }
        await db.SaveChangesAsync(ct);
    }

    internal static async Task DiscardAsync(SataxisDbContext db, long[] ids, bool agile, CancellationToken ct)
    {
        var rows = await db.PersonAccessExclusions.IgnoreQueryFilters().AsTracking()
            .Where(x => agile ? x.PendingAgileAssignmentId.HasValue && ids.Contains(x.PendingAgileAssignmentId.Value)
                : x.PendingPositionAssignmentId.HasValue && ids.Contains(x.PendingPositionAssignmentId.Value))
            .ToListAsync(ct);
        if (rows.Count == 0) return;
        foreach (var r in rows)
        {
            r.PendingAgileAssignmentId = null;
            r.PendingPositionAssignmentId = null;
            r.WithdrawsId = null;
            if (r.IsDeleted) continue;
            r.IsDeleted = true;
            r.DeletedAt = DateTimeOffset.UtcNow;
            r.RemovalReason = CancelReason;
        }
        await db.SaveChangesAsync(ct);
    }

    internal static bool Matches(PersonAccessExclusion rule, EffectiveAccessOrigin source) =>
        source.SourceType switch
        {
            "FormalPositionRole" or "FormalContextualRole" => rule.PositionId.HasValue
                && source.PositionId == rule.PositionId && source.OrganizationUnitId == rule.OrganizationUnitId,
            "PersonAgileRoleAssignment" => rule.AgileRoleId.HasValue && source.AgileRoleId == rule.AgileRoleId
                && source.StructureId.HasValue && source.StructureId == (source.StructureType switch
                {
                    "Tribe" => rule.TribeId, "Squad" => rule.SquadId,
                    "Chapter" => rule.ChapterId, "Guild" => rule.GuildId, _ => null
                }),
            _ => false
        };

    internal static bool AllowsTargetPath(EffectiveAccessOrigin origin, TechnicalRoleResolvedTarget target,
        IReadOnlyList<TechnicalRoleResolutionStep> path) =>
        (target.TargetKind != TechnicalRoleResolvedKinds.TechnicalPermission || origin.ExcludedPermissions?.Contains(target.TargetId) != true)
        && !path.Any(step => origin.ExcludedRoles?.Contains(step.TechnicalRoleId) == true);

    internal static void Filter(Dictionary<long, List<EffectiveAccessOrigin>> targets,
        IReadOnlyList<PersonAccessExclusion> rules, bool role)
    {
        if (rules.Count == 0) return;
        foreach (var (target, origins) in targets.ToArray())
        {
            for (var i = origins.Count - 1; i >= 0; i--)
            {
                var origin = origins[i];
                var applicable = rules.Where(r => Matches(r, origin)).ToArray();
                if (applicable.Length == 0) continue;
                if (applicable.Any(r => (r.LaborRoleId.HasValue && r.LaborRoleId == origin.LaborRoleId)
                    || (role ? r.TechnicalRoleId : r.TechnicalPermissionId) == target))
                    origins.RemoveAt(i);
                else if (role)
                    origins[i] = origin with
                    {
                        ExcludedRoles = applicable.Select(r => r.TechnicalRoleId).OfType<long>().ToHashSet(),
                        ExcludedPermissions = applicable.Select(r => r.TechnicalPermissionId).OfType<long>().ToHashSet()
                    };
            }
            if (origins.Count == 0) targets.Remove(target);
        }
    }

    internal static async Task<IReadOnlyList<PersonAccessExclusion>> AtAsync(SataxisDbContext db,
        long personId, DateTimeOffset at, CancellationToken ct, long? proposedAgileStart = null,
        long? ignoreAssignment = null, bool ignoreAgile = false)
    {
        if (personId <= 0) return [];
        var rules = await db.PersonAccessExclusions.AsNoTracking().Where(r => !r.IsDeleted && r.PersonId == personId).ToListAsync(ct);
        if (ignoreAssignment.HasValue)
            rules.RemoveAll(r => (ignoreAgile ? r.PendingAgileAssignmentId : r.PendingPositionAssignmentId) == ignoreAssignment);
        if (rules.Count == 0) return rules;
        var positionIds = rules.Select(x => x.PendingPositionAssignmentId).OfType<long>().Distinct().ToArray();
        var agileIds = rules.Select(x => x.PendingAgileAssignmentId).OfType<long>().Distinct().ToArray();
        if (positionIds.Length > 0)
        {
            var started = await db.PersonOrganizationalAssignments.IgnoreQueryFilters().AsNoTracking()
                .Where(x => !x.IsDeleted && x.PersonId == personId && positionIds.Contains(x.Id) && x.ValidFrom <= at)
                .Select(x => x.Id).ToListAsync(ct);
            rules.RemoveAll(r => r.PendingPositionAssignmentId is long id && !started.Contains(id));
        }
        if (agileIds.Length > 0)
        {
            var started = await AgileEffectiveAssignmentQuery.At(db, at)
                .Where(x => x.PersonId == personId && agileIds.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct);
            rules.RemoveAll(r => r.PendingAgileAssignmentId is long id && id != proposedAgileStart && !started.Contains(id));
        }
        var removed = rules.Select(r => r.WithdrawsId).OfType<long>().ToHashSet();
        rules.RemoveAll(r => r.WithdrawsId.HasValue || removed.Contains(r.Id));
        return rules;
    }
}
