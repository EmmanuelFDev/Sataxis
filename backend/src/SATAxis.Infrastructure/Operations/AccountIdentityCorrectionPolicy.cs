using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

// Corregir una clave nunca resuelta no equivale a renombrar una identidad física.
internal static class AccountIdentityCorrectionPolicy
{
    internal const string BlockedMessage = "No se puede corregir el nombre ni el dominio: la Cuenta conserva identidad externa, evidencia física o trabajos sin resolver.";

    internal static async Task<HashSet<long>> EligibleAsync(SataxisDbContext db, IReadOnlyCollection<long> accountIds,
        CancellationToken ct)
    {
        var ids = accountIds.Distinct().ToArray();
        if (ids.Length == 0) return [];
        var eligible = (await db.Accounts.IgnoreQueryFilters().AsNoTracking()
            .Where(x => ids.Contains(x.Id) && !x.IsDeleted && x.AccountType == "Named"
                && !x.LastLoginAt.HasValue && !x.CreatedOnPlatformAt.HasValue)
            .Select(x => x.Id).ToArrayAsync(ct)).ToHashSet();
        if (eligible.Count == 0) return eligible;
        eligible.ExceptWith(await db.AccountTechnicalConnections.IgnoreQueryFilters().AsNoTracking()
            .Where(x => ids.Contains(x.AccountId) && (x.IsDeleted || x.DiscoveredAt.HasValue
                || x.ExternalAccountId != null && x.ExternalAccountId != ""
                || x.ObservedStatus != null && x.ObservedStatus != ""
                || x.ResolutionStatus != AccountTechnicalConnectionResolutionStatuses.PendingResolution
                    && x.ResolutionStatus != AccountTechnicalConnectionResolutionStatuses.NotFound
                    && x.ResolutionStatus != AccountTechnicalConnectionResolutionStatuses.TechnicalError))
            .Select(x => x.AccountId).Distinct().ToArrayAsync(ct));
        if (eligible.Count == 0) return eligible;
        eligible.ExceptWith(await db.AccountDiscoveryObservations.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.AccountId.HasValue && ids.Contains(x.AccountId.Value))
            .Select(x => x.AccountId!.Value).Distinct().ToArrayAsync(ct));
        eligible.ExceptWith(await db.AccountTechnicalRoleAssignments.IgnoreQueryFilters().AsNoTracking()
            .Where(x => ids.Contains(x.AccountId) && (x.IsDeleted || x.AssignedAt.HasValue || x.LastObservedAt.HasValue
                || x.LastVerifiedAt.HasValue || x.ObservedState != TechnicalAccessAssignmentStates.Unknown || x.EvidenceReference != ""))
            .Select(x => x.AccountId).Distinct().ToArrayAsync(ct));
        eligible.ExceptWith(await db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters().AsNoTracking()
            .Where(x => ids.Contains(x.AccountId) && (x.IsDeleted || x.GrantedAt.HasValue || x.LastObservedAt.HasValue
                || x.LastVerifiedAt.HasValue || x.ObservedState != TechnicalAccessAssignmentStates.Unknown || x.EvidenceReference != ""))
            .Select(x => x.AccountId).Distinct().ToArrayAsync(ct));
        eligible.ExceptWith(await db.CertificationItems.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.AccountId.HasValue && ids.Contains(x.AccountId.Value))
            .Select(x => x.AccountId!.Value).Distinct().ToArrayAsync(ct));
        eligible.ExceptWith(await AccessIdentityCorrectionHistory.IdentityBlockingDeviations(db)
            .Where(x => x.AccountId.HasValue && ids.Contains(x.AccountId.Value))
            .Select(x => x.AccountId!.Value).Distinct().ToArrayAsync(ct));
        eligible.ExceptWith(await db.PlatformAccessChangeEvidence.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.AccountId.HasValue && ids.Contains(x.AccountId.Value) && x.Operation != TechnicalPermissionOperationTypes.Query)
            .Select(x => x.AccountId!.Value).Distinct().ToArrayAsync(ct));
        if (eligible.Count == 0) return eligible;

        var candidates = eligible.ToArray();
        // Incluye historia retirada y todos los intentos, no sólo el último resultado visible.
        var tasks = await AccessRemediationDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.AccountId.HasValue && candidates.Contains(x.AccountId.Value)).ToArrayAsync(ct);
        var blocked = await AccessIdentityCorrectionHistory.BlockingTasksAsync(db, tasks, ct);
        eligible.ExceptWith(tasks.Where(x => blocked.Contains(x.Id)).Select(x => x.AccountId!.Value));
        return eligible;
    }
}
