using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

internal static class ManualFailureRecoveryPolicy
{
    internal static bool IsCandidate(AccessRemediationTask task) => !task.IsAutomatic && !task.IsDryRunOnly
        && task.Status == AccessRemediationStatuses.Failed && task.ExecutedAt.HasValue
        && task.VerifiedAt >= task.ExecutedAt && task.VerifierSysUserId.HasValue;

    internal static async Task RequireAsync(SataxisDbContext db, AccessRemediationTask task, CancellationToken ct)
    {
        if (!IsCandidate(task) || await db.SapRoleWriteAttempts.IgnoreQueryFilters().AnyAsync(x =>
                x.AccessRemediationTaskId == task.Id, ct)
            || await db.ExecutionQueueItems.IgnoreQueryFilters().AnyAsync(x =>
                x.EntityType == nameof(AccessRemediationTask) && x.EntityId == task.Id
                && (x.JobType == ExecutionQueueTypes.AccessRemediationExecution
                    || x.JobType == ExecutionQueueTypes.GrantPermission || x.JobType == ExecutionQueueTypes.RevokePermission), ct))
            throw new InvalidOperationException("La resolución requiere un fallo de verificación manual sin intentos de escritura del Worker ni envíos SAP.");
    }
}
