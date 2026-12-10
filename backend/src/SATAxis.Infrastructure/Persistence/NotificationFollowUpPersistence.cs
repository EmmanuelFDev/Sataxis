using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Persistence;

internal static class NotificationFollowUpPersistence
{
    internal static void PrepareCycles(SataxisDbContext db)
    {
        foreach (var entry in db.ChangeTracker.Entries<AccessRemediationTask>().Where(x => x.State == EntityState.Modified))
        {
            var task = entry.Entity;
            var previous = entry.Property(x => x.Status).OriginalValue;
            var reopened = task.Status is "Created" or "PendingApproval" && previous != task.Status
                && previous is "Failed" or "Rejected" or "Cancelled" or "Closed" or "Verified" or "Executed" or "VerificationPending";
            var redefined = entry.Property(x => x.EffectiveOperationHash).OriginalValue != task.EffectiveOperationHash
                || entry.Property(x => x.RemediationType).OriginalValue != task.RemediationType
                || entry.Property(x => x.AccountId).OriginalValue != task.AccountId
                || entry.Property(x => x.ConnectorId).OriginalValue != task.ConnectorId
                || entry.Property(x => x.TechnicalRoleId).OriginalValue != task.TechnicalRoleId
                || entry.Property(x => x.TechnicalPermissionId).OriginalValue != task.TechnicalPermissionId;
            var enteredReasonWait = AccessRemediationReasonPending.IsPending(task)
                && (previous != "Created"
                    || OperationReasonContextStorage.Read(entry.Property(x => x.OperationReasonContextJson).OriginalValue)?.DeferredApprovalLevels is not { Count: > 0 });
            if (reopened || redefined || enteredReasonWait) task.NotificationCycleId = Guid.NewGuid();
        }
    }

    internal static async Task<string> AccessCycleAsync(SataxisDbContext db, AccessRemediationTask task, CancellationToken ct)
    {
        var workflow = db.ApprovalWorkflows.Local.FirstOrDefault(x => x.IsCurrent && x.SourceType == "Access" && x.SourceId == task.PublicId)
            ?? await db.ApprovalWorkflows.AsNoTracking().SingleOrDefaultAsync(x => x.IsCurrent && x.SourceType == "Access" && x.SourceId == task.PublicId, ct);
        // También las operaciones sin aprobaciones tienen ciclo propio; nunca se agrupa por Cuenta o Conector.
        if (task.NotificationCycleId == Guid.Empty) return string.Empty;
        var identity = $"{task.NotificationCycleId:D}|{workflow?.PublicId:D}|{task.EffectiveOperationHash}|{task.RemediationType}|{task.AccountId}|{task.ConnectorId}|{task.TechnicalRoleId}|{task.TechnicalPermissionId}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }

    internal static async Task CaptureAccessCycleAsync(SataxisDbContext db, NotificationOccurrence occurrence, CancellationToken ct)
    {
        if (occurrence.SourceType != "Access" || occurrence.Kind is "ApprovalPending" or "ApprovalResolved") return;
        var task = db.AccessRemediationTasks.Local.FirstOrDefault(x => x.PublicId == occurrence.SourceId)
            ?? await db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == occurrence.SourceId, ct);
        if (task is not null) occurrence.AccessCycleKey = await AccessCycleAsync(db, task, ct);
    }

    internal static async Task PrepareAsync(SataxisDbContext db, CancellationToken ct)
    {
        foreach (var entry in db.ChangeTracker.Entries<ExecutionQueueItem>().Where(x => x.State is EntityState.Added or EntityState.Modified).ToArray())
        {
            var item = entry.Entity;
            if (item.IsDeleted || item.JobType == ExecutionQueueTypes.Notification
                || entry.State == EntityState.Modified && entry.Property(x => x.Status).OriginalValue == item.Status
                    && entry.Property(x => x.FinishedAt).OriginalValue == item.FinishedAt) continue;
            var candidates = await db.NotificationOccurrences.Where(x => x.ExecutionId == item.PublicId && x.Severity == "Error"
                && x.Kind != SATAxis.Application.Notifications.OrganizationalNoticeContext.Kind
                && !x.EventKey.StartsWith("governedresult:")).ToListAsync(ct);
            if (candidates.Count == 0) continue;
            var finals = await db.NotificationOccurrences.AsNoTracking().Where(x => x.ExecutionId == item.PublicId
                && (x.Kind == "ProcessResult" || x.Kind == "ConnectorRecovery" || x.Kind == "ConnectorFailure"
                    || x.Kind == "AccessVerificationResult")).ToListAsync(ct);
            var evidence = finals.Concat(db.NotificationOccurrences.Local.Where(x => x.ExecutionId == item.PublicId
                    && x.Kind is "ProcessResult" or "ConnectorRecovery" or "ConnectorFailure" or "AccessVerificationResult"))
                .OrderByDescending(x => x.OccurredAt).FirstOrDefault();
            var resultKey = evidence?.EventKey;
            // Completed con resultado funcional fallido/advertencias no acredita recuperación.
            var currentWarnings = item.Status == ExecutionQueueStatuses.Completed
                && OrganizationalNoticeService.HasWarnings(item.ResultJson);
            var state = item.Status switch
            {
                "Retry" or "Running" or "Queued" => "Retrying",
                "Cancelled" => "Cancelled",
                "Failed" => "Failed",
                "Completed" when currentWarnings => "Warning",
                "Completed" when evidence?.Severity == "Success" => "CompletedAfterRetry",
                "Completed" when evidence?.Severity == "Warning" => "Warning",
                "Completed" when evidence?.Severity == "Error" => "Failed",
                _ => null
            };
            if (state is null) continue;
            var at = item.FinishedAt ?? DateTimeOffset.UtcNow;
            var evidenceMatchesTransition = evidence is not null && item.FinishedAt.HasValue
                && evidence.OccurredAt == item.FinishedAt.Value;
            var evidenceKey = evidenceMatchesTransition
                ? evidence!.EventKey
                : $"queue:{item.PublicId:D}:{item.Status}:{at.UtcTicks}";
            foreach (var occurrence in candidates.Where(x => x.OccurredAt < at))
            {
                if (occurrence.SourceType == "Access")
                {
                    var task = db.AccessRemediationTasks.Local.FirstOrDefault(x => x.PublicId == occurrence.SourceId)
                        ?? await db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == occurrence.SourceId, ct);
                    if (task is null || occurrence.AccessCycleKey.Length == 0
                        || occurrence.AccessCycleKey != await AccessCycleAsync(db, task, ct)) continue;
                }
                // Una captura fallida dentro de una certificación no se recupera por el éxito global de la campaña.
                if (occurrence.Kind == "ConnectorFailure" && item.JobType != ExecutionQueueTypes.ConnectorRead
                    && evidence?.ResourceType != nameof(Connector)) continue;
                var code = state == "CompletedAfterRetry" ? occurrence.Kind switch
                {
                    "ConnectorFailure" => "Recovered",
                    "AccessVerificationResult" => "Verified",
                    _ => state
                } : state;
                await AppendAsync(db, occurrence, code, at, evidenceKey,
                    evidenceMatchesTransition ? evidence!.PublicId : null,
                    code is "Recovered" or "CompletedAfterRetry" or "Verified" or "Cancelled", ct);
            }
        }

        foreach (var entry in db.ChangeTracker.Entries<AccessRemediationTask>().Where(x => x.State == EntityState.Modified).ToArray())
        {
            var task = entry.Entity;
            if (task.IsDeleted || entry.Property(x => x.Status).OriginalValue == task.Status
                && entry.Property(x => x.ExecutedAt).OriginalValue == task.ExecutedAt
                && entry.Property(x => x.VerifiedAt).OriginalValue == task.VerifiedAt) continue;
            var cycle = await AccessCycleAsync(db, task, ct);
            if (cycle.Length == 0) continue;
            var candidates = await db.NotificationOccurrences.Where(x => x.SourceType == "Access" && x.SourceId == task.PublicId
                && x.AccessCycleKey == cycle && (x.Kind == "AccessExecutionResult" || x.Kind == "AccessVerificationResult" || x.Kind == "ProcessResult")).ToListAsync(ct);
            var state = task.Status switch
            {
                "Verified" when task.VerifiedAt.HasValue => "Verified",
                "Executed" or "VerificationPending" when task.ExecutedAt.HasValue => "Executed",
                "Running" or "PendingExecution" or "Queued" => "Retrying",
                "Cancelled" => "Cancelled",
                "Failed" => "Failed",
                _ => null
            };
            if (state is null) continue;
            var at = state == "Verified" ? task.VerifiedAt!.Value : state == "Executed" ? task.ExecutedAt!.Value : DateTimeOffset.UtcNow;
            var evidence = db.NotificationOccurrences.Local.Where(x => x.SourceId == task.PublicId && x.AccessCycleKey == cycle && x.OccurredAt == at)
                .OrderByDescending(x => x.Kind == "AccessVerificationResult").FirstOrDefault();
            var key = evidence?.EventKey ?? $"access:{task.PublicId:D}:{cycle}:{state}:{at.UtcTicks}";
            foreach (var occurrence in candidates.Where(x => x.OccurredAt < at))
            {
                var verification = occurrence.Kind == "AccessVerificationResult";
                // Un resultado de verificación sólo lo resuelve otra verificación del mismo ciclo.
                if (verification && state == "Executed") continue;
                if (occurrence.Severity != "Error" && (state != "Verified" || verification && occurrence.Severity != "Warning"
                    || occurrence.Kind == "ProcessResult" && occurrence.Severity == "Warning")) continue;
                var code = state == "Executed" && occurrence.Severity == "Error" ? "CompletedAfterRetry" : state;
                await AppendAsync(db, occurrence, code, at, key, evidence?.PublicId,
                    code is "Verified" or "CompletedAfterRetry" or "Cancelled", ct);
            }
        }
    }

    internal static async Task GovernedResultAsync(SataxisDbContext db, NotificationOccurrence evidence, string outcome, CancellationToken ct)
    {
        if (!evidence.ExecutionId.HasValue) return;
        var state = outcome switch
        {
            ExecutionQueueStatuses.Completed => "CompletedAfterRetry",
            ExecutionQueueStatuses.Cancelled => "Cancelled",
            ExecutionQueueStatuses.Rejected => "Rejected",
            _ => "Failed"
        };
        var failures = await db.NotificationOccurrences.Where(x => x.ExecutionId == evidence.ExecutionId
            && (x.Kind == "ProcessResult" && x.Severity == "Error"
                || x.Kind == SATAxis.Application.Notifications.OrganizationalNoticeContext.Kind
                    && x.AccessCycleKey == evidence.AccessCycleKey
                    && (x.Severity == "Error" || x.EventKey.Contains(":attention:")))
            && x.OccurredAt < evidence.OccurredAt).ToListAsync(ct);
        foreach (var failure in failures)
            await AppendAsync(db, failure, state, evidence.OccurredAt, evidence.EventKey, evidence.PublicId, state != "Failed", ct);
    }

    internal static async Task RegisteredResultAsync(SataxisDbContext db, NotificationOccurrence evidence, CancellationToken ct)
    {
        if (!RegisteredRunNotice.IsNotice(evidence) || evidence.Kind != "ProcessResult" || evidence.Severity != "Success") return;
        foreach (var failure in await db.NotificationOccurrences.Where(x => x.SourceType == RegisteredRunNotice.Source
                     && x.SourceId == evidence.SourceId && x.Kind == "ProcessResult" && x.Severity == "Error"
                     && x.EventKey.StartsWith(RegisteredRunNotice.Prefix) && x.OccurredAt < evidence.OccurredAt).ToArrayAsync(ct))
            await AppendAsync(db, failure, "CompletedAfterRetry", evidence.OccurredAt, evidence.EventKey, evidence.PublicId, true, ct);
    }

    private static async Task AppendAsync(SataxisDbContext db, NotificationOccurrence occurrence, string state,
        DateTimeOffset at, string evidenceKey, Guid? evidenceId, bool final, CancellationToken ct)
    {
        if (db.NotificationFollowUps.Local.Any(x => x.NotificationOccurrenceId == occurrence.Id && (x.IsFinal || x.EvidenceKey == evidenceKey))
            || await db.NotificationFollowUps.AnyAsync(x => x.NotificationOccurrenceId == occurrence.Id && (x.IsFinal || x.EvidenceKey == evidenceKey), ct)) return;
        db.NotificationFollowUps.Add(new NotificationFollowUp
        {
            NotificationOccurrenceId = occurrence.Id, Occurrence = occurrence, EvidenceKey = evidenceKey,
            EvidenceEventId = evidenceId, State = state, OccurredAt = at, IsFinal = final
        });
    }
}
