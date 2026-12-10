using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Persistence;

internal static partial class NotificationPublicationPersistence
{
    internal static bool NeedsResultTransaction(SataxisDbContext db) => db.ChangeTracker.Entries().Any(entry =>
        entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
        && entry.Entity is ExecutionQueueItem or AccessRemediationTask or AccessRemediationTaskOrigin
            or ExecutionQueueItemResource or SapRoleWriteAttempt or ReportRun or ConnectorRun
            or CertificationCampaignRun or ApplicationConnectorAccountRecipient);

    private static async Task PublishGovernedResultsAsync(SataxisDbContext db, NotificationPublisher publisher, CancellationToken ct)
    {
        var queueChanges = db.ChangeTracker.Entries<ExecutionQueueItem>()
            .Where(entry => entry.State == EntityState.Added || entry.State == EntityState.Modified
                && (entry.Property(item => item.Status).IsModified || entry.Property(item => item.FinishedAt).IsModified
                    || entry.Property(item => item.IsDeleted).IsModified)
                // Tomar un hijo ya pendiente no puede cerrar su operación. No leer
                // ni reservar otra vez todo el árbol durante ese claim técnico.
                && !(entry.Entity.ParentExecutionQueueItemId.HasValue
                    && entry.Entity.Status == ExecutionQueueStatuses.Running
                    && entry.Property(item => item.Status).OriginalValue is ExecutionQueueStatuses.Queued
                        or ExecutionQueueStatuses.Scheduled or ExecutionQueueStatuses.Retry))
            .Select(entry => entry.Entity).ToArray();
        // El inicio técnico conserva el acceso pendiente. Evaluar los demás cambios del guardado
        // por separado para que una verificación, baja o cambio de ciclo sí despierte a sus causas.
        var accessChanges = db.ChangeTracker.Entries<AccessRemediationTask>()
            .Where(entry => entry.State == EntityState.Modified
                && (entry.Property(task => task.Status).IsModified
                    && !(entry.Property(task => task.Status).OriginalValue == AccessRemediationStatuses.PendingExecution
                        && entry.Entity.Status == AccessRemediationStatuses.Running)
                    || entry.Property(task => task.VerifiedAt).IsModified
                    || entry.Property(task => task.ExecutedAt).IsModified || entry.Property(task => task.IsDeleted).IsModified
                    || entry.Property(task => task.NotificationCycleId).OriginalValue != entry.Entity.NotificationCycleId))
            .Select(entry => entry.Entity.Id)
            .Concat(db.ChangeTracker.Entries<SapRoleWriteAttempt>()
                .Where(entry => entry.State == EntityState.Modified && entry.Property(attempt => attempt.ResolvedAt).IsModified)
                .Select(entry => entry.Entity.AccessRemediationTaskId)).Distinct().ToArray();
        var resourceChanges = db.ChangeTracker.Entries<ExecutionQueueItemResource>()
            .Where(entry => entry.State is EntityState.Added or EntityState.Deleted
                || entry.State == EntityState.Modified && entry.Property(row => row.IsDeleted).IsModified)
            .Select(entry => entry.Property(row => row.ExecutionQueueItemId).CurrentValue).Distinct().ToArray();
        var originChanges = db.ChangeTracker.Entries<AccessRemediationTaskOrigin>()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .SelectMany(entry => new[] { entry.Entity.ExecutionQueueItemId, entry.Property(origin => origin.ExecutionQueueItemId).OriginalValue })
            .Where(id => id > 0).Distinct().ToArray();
        var retirementIdentities = db.ChangeTracker.Entries<ApplicationConnectorAccountRecipient>()
            .Where(entry => entry.State == EntityState.Deleted || entry.State == EntityState.Modified
                && (entry.Property(row => row.Status).IsModified || entry.Property(row => row.IsDeleted).IsModified))
            .Select(entry => entry.Entity.AccountTechnicalConnectionId).Distinct().ToArray();
        var retirementAccounts = retirementIdentities.Length == 0 ? [] : await db.AccountTechnicalConnections.IgnoreQueryFilters().AsNoTracking()
            .Where(identity => retirementIdentities.Contains(identity.Id)).Select(identity => identity.AccountId).Distinct().ToArrayAsync(ct);
        if (queueChanges.Length == 0 && accessChanges.Length == 0 && resourceChanges.Length == 0 && originChanges.Length == 0 && retirementAccounts.Length == 0) return;

        var queue = ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters();
        var affected = queueChanges.Where(item => item.Id > 0).ToDictionary(item => item.Id);
        if (retirementAccounts.Length > 0)
            foreach (var item in await queue.Where(item => !item.IsDeleted && item.EntityType == nameof(Account)
                         && item.EntityId.HasValue && retirementAccounts.Contains(item.EntityId.Value)
                         && db.AccessChangeEntitySnapshots.Any(snapshot => snapshot.ExecutionQueueItemId == item.Id && !snapshot.IsDeleted
                             && snapshot.AppliedAt.HasValue && snapshot.ApplicationCheckpointJson != null
                             && snapshot.ApplicationCheckpointJson.Contains("\"formalCatalogNotice\""))
                         && !db.NotificationOccurrences.Any(notice => notice.SourceType == CatalogModelNotice.SourceType
                             && notice.SourceId == item.PublicId && notice.EventKey.EndsWith(":applied"))).ToArrayAsync(ct))
                affected.TryAdd(item.Id, item);
        var changedCauseIds = resourceChanges.Concat(originChanges).Distinct().ToArray();
        if (changedCauseIds.Length > 0)
            foreach (var item in await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, changedCauseIds)
                         .AsNoTracking().IgnoreQueryFilters().ToListAsync(ct))
                affected.TryAdd(item.Id, item);
        if (accessChanges.Length > 0)
        {
            var accessJobs = await queue.Where(item => !item.IsDeleted && item.EntityType == nameof(AccessRemediationTask)
                && item.EntityId.HasValue && accessChanges.Contains(item.EntityId.Value)).ToListAsync(ct);
            foreach (var item in accessJobs) affected.TryAdd(item.Id, item);
        }
        // Un acceso compartido puede tener su cola bajo otra operación. Su origen causal
        // también debe reevaluar el tramo al cambiar la ejecución o verificación.
        var ancestors = await GovernedOperationSummaryQuery.WithAncestorsAsync(db,
            affected.Values.Concat(queueChanges.Where(item => item.Id <= 0)).ToArray(), ct);
        var visitedAccessIds = new HashSet<long>();
        while (true)
        {
            var linkedAccessIds = ancestors.Values.Where(item => item.EntityType == nameof(AccessRemediationTask) && item.EntityId.HasValue)
                .Select(item => item.EntityId!.Value).Concat(accessChanges).Distinct().Where(visitedAccessIds.Add).ToArray();
            if (linkedAccessIds.Length == 0) break;
            var originIds = await db.Set<AccessRemediationTaskOrigin>().AsNoTracking()
                .Where(origin => linkedAccessIds.Contains(origin.AccessRemediationTaskId))
                .Select(origin => origin.ExecutionQueueItemId).Distinct().ToArrayAsync(ct);
            var causes = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, originIds)
                .AsNoTracking().IgnoreQueryFilters().ToListAsync(ct);
            ancestors = await GovernedOperationSummaryQuery.WithAncestorsAsync(db, ancestors.Values.Concat(causes).ToArray(), ct);
        }
        await PublishCatalogControlsAsync(db, queueChanges, ancestors, ct);
        await OrganizationalNoticeService.PublishChangesAsync(db, ancestors.Values, ct);
        await FormalCatalogNotice.PublishChangesAsync(db, ancestors.Values, ct);
        await IndependentProcessNotice.RefreshAsync(db, ancestors.Values, ct);
        await CertificationExceptionBatchNotice.RefreshAsync(db, ancestors.Values, ct);
        await PublishGovernedRootResultsAsync(db, publisher, ancestors, ct);
    }

    internal static async Task PublishDeferredGovernedResultsAsync(SataxisDbContext db,
        IEnumerable<ExecutionQueueItem> items, CancellationToken ct)
    {
        var ancestors = await GovernedOperationSummaryQuery.WithAncestorsAsync(db, items.ToArray(), ct);
        await IndependentProcessNotice.RefreshAsync(db, ancestors.Values, ct);
        await CertificationExceptionBatchNotice.RefreshAsync(db, ancestors.Values, ct);
        await PublishGovernedRootResultsAsync(db, new NotificationPublisher(db), ancestors, ct, includeLeaves: true);
    }

    private static async Task PublishGovernedRootResultsAsync(SataxisDbContext db, NotificationPublisher publisher,
        IReadOnlyDictionary<long, ExecutionQueueItem> ancestors, CancellationToken ct, bool includeLeaves = false)
    {
        var roots = ancestors.Values.Where(item => !item.IsDeleted && GovernedExecutionQueueJobTypes.Contains(item.JobType))
            .Select(item => GovernedOperationSummaryQuery.OutermostGovernedTask(item, ancestors)).DistinctBy(item => item.Id)
            .Select(item => item.Id).ToArray();
        var snapshots = await GovernedOperationSummaryQuery.ForTasksAsync(db, roots, true, ct);
        foreach (var candidate in snapshots.Where(row => row.HasChildren || includeLeaves).OrderBy(row => row.Task.Id))
        {
            var item = candidate.Task;
            if (TemporalCatalogNotice.IsAuthorization(item) || IndependentProcessNotice.IsAuthorization(item)) continue;
            if (await IndependentProcessNotice.QueueAsync(db, item, ct)) continue;
            if (await CatalogModelNotice.OwnsAppliedTaskAsync(db, item, ct)) continue;
            if (await OrganizationalNoticeMetadata.OwnsStagesAsync(db, item, ct)
                || await OrganizationalNoticeMetadata.ReadAppliedAsync(db, item, ct) is not null
                || await OrganizationalNoticeService.IsIncludedAccountPreparationAsync(db, item, ct)) continue;
            if (db.DeferOrganizationalResults)
            {
                db.DeferredOrganizationalResultTasks.Add(item.PublicId);
                continue;
            }
            await OperationFinalNotice.LockAsync(db, item.PublicId, ct);
            var snapshot = (await GovernedOperationSummaryQuery.ForTasksAsync(db, [item.Id], true, ct)).Single();
            if (snapshot.NotificationPending) continue;
            if (await CatalogRequestAttentionNotice.PublishAsync(db, item, ct)) continue;
            if (await GovernedResultNoticeIdentity.WasCompletedAsync(db, item, ct)) continue;
            var summary = snapshot.Summary;
            var finalOutcome = snapshot.NotificationOutcome;
            if (!await OperationFinalNotice.CanPublishAsync(db, item.PublicId, finalOutcome, false, ct)) continue;
            var failed = finalOutcome == ExecutionQueueStatuses.Failed;
            var rejected = finalOutcome == ExecutionQueueStatuses.Rejected;
            var cancelled = finalOutcome == ExecutionQueueStatuses.Cancelled;
            var stage = summary.Applied
                ? "El cambio del modelo se aplicó. El resultado de los trabajos derivados no revierte ese cambio."
                : "La operación del modelo terminó sin acreditar su aplicación completa. Cancelar trabajos no demuestra reversión de efectos externos.";
            var followUp = summary.ChildSummary.VerificationPending > 0
                ? "La verificación sigue pendiente. Consulte la ficha antes de reintentar."
                : "Consulte la ficha para revisar el seguimiento y las acciones disponibles.";
            var context = await NotificationContextQuery.ForExecutionAsync(db, item, item.PublicId.ToString("D"), ct);
            var resource = await NotificationEventResources.CaptureAsync(db, item, ct);
            var occurrence = new NotificationOccurrence
            {
                EventKey = finalOutcome == ExecutionQueueStatuses.Completed
                    ? GovernedResultNoticeIdentity.CompletedKey(item)
                    : $"governedresult:{item.PublicId:D}:final:{finalOutcome}",
                Kind = "ProcessResult", ExecutionId = item.PublicId,
                OccurredAt = DateTimeOffset.UtcNow, Title = SATAxis.Application.Notifications.NotificationEventTitles.Operation(context.Operation, context.Resource, finalOutcome),
                Summary = NotificationContextQuery.Summary(context,
                    $"{stage} Se conserva el historial de los intentos y sus resultados. {followUp}"),
                Severity = failed ? "Error" : rejected || cancelled ? "Warning" : "Success",
                SourceType = "Model", SourceId = item.PublicId,
                ResourceType = resource?.ResourceType ?? item.EntityType, ResourceId = resource?.ResourceId,
                PermissionModule = "access-change-tasks", Reference = context.Resource
            };
            await publisher.PublishAsync(occurrence, item.RequestedBySysUserId.HasValue ? [item.RequestedBySysUserId.Value] : [], "Solicitante", ct);
            var evidence = db.NotificationOccurrences.Local.FirstOrDefault(x => x.EventKey == occurrence.EventKey)
                ?? await db.NotificationOccurrences.AsNoTracking().SingleAsync(x => x.EventKey == occurrence.EventKey, ct);
            await NotificationFollowUpPersistence.GovernedResultAsync(db, evidence, finalOutcome, ct);
        }
    }
}
