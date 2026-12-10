using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private async Task<ExecutionQueueItemDto?> WithRecipientNeedClosureAsync(long id,
        Func<CancellationToken, Task<ExecutionQueueItemDto?>> transition, CancellationToken cancellationToken,
        bool requireTransaction = false)
    {
        // El cierre operativo conserva lease, intento, control y concurrencia.
        // Sólo se evita la continuación de accesos en trabajos de reportes.
        if (_recipientAccess is not null && await IsReportClosureAsync(id, cancellationToken))
        {
            return _db.Database.IsRelational()
                ? await SataxisEfTransaction.ExecuteAsync(_db, transition, cancellationToken, IsolationLevel.ReadCommitted)
                : await transition(cancellationToken);
        }

        async Task<ExecutionQueueItemDto?> ApplyAsync(CancellationToken ct)
        {
            if (_recipientAccess is not null)
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var deferred = _db.DeferOrganizationalResults;
            var ownsGeneration = _recipientAccess is not null && !deferred;
            Guid[] deferredTasks = [];
            _db.DeferOrganizationalResults = deferred || _recipientAccess is not null;
            ExecutionQueueItemDto? result;
            try
            {
                result = await transition(ct);
                if (_recipientAccess is not null
                    && result?.Status is ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Cancelled)
                    await _recipientAccess().ReevaluateUnusedRecipientsByInternalIdAsync(id, ct);
                if (result?.JobType == ExecutionQueueTypes.AccessRemediationExecution
                    && result.RequestSource == "SATAxis.VerificacionCierreReceptor")
                    await AccountRecipientRetentionReviewService.CompleteChildAsync(_db, id, ct);
                if (ownsGeneration) deferredTasks = _db.DeferredOrganizationalResultTasks.ToArray();
            }
            finally
            {
                _db.DeferOrganizationalResults = deferred;
                if (ownsGeneration) _db.DeferredOrganizationalResultTasks.Clear();
            }
            // La continuación puede crear consultas físicas después de guardar Completed.
            // Publicar el resultado del tramo sólo al cerrar esa generación, en la misma transacción.
            if (ownsGeneration && result is not null)
            {
                var item = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [id])
                    .AsNoTracking().SingleAsync(ct);
                var related = deferredTasks.Length == 0 ? [] : await ExecutionQueueDependencyQuery.ReadCommitted(_db)
                    .AsNoTracking().Where(row => row.Id != id && deferredTasks.Contains(row.PublicId)).ToArrayAsync(ct);
                await OrganizationalNoticeService.PublishChangesAsync(_db, new[] { item }.Concat(related), ct);
                await FormalCatalogNotice.PublishChangesAsync(_db, new[] { item }.Concat(related), ct);
                await NotificationPublicationPersistence.PublishDeferredGovernedResultsAsync(_db, new[] { item }.Concat(related), ct);
                if (_db.ChangeTracker.HasChanges()) await _db.SaveChangesAsync(ct);
            }
            return result;
        }

        // El cierre del trabajo y la reevaluación se confirman juntos. Un fallo
        // de auditoría no puede dejar Completed sin su continuación de retiro.
        return _db.Database.IsRelational() && (_recipientAccess is not null || requireTransaction)
            ? await SataxisEfTransaction.ExecuteAsync(_db, ApplyAsync, cancellationToken,
                _recipientAccess is not null ? IsolationLevel.Serializable : IsolationLevel.ReadCommitted)
            : await ApplyAsync(cancellationToken);
    }

    private sealed record ScheduledReportClosurePayload(long ScheduledJobId);
    private static readonly JsonSerializerOptions ReportClosureJson = new(JsonSerializerDefaults.Web);

    private async Task<bool> IsReportClosureAsync(long id, CancellationToken ct)
    {
        var item = await _db.ExecutionQueueItems.AsNoTracking().Where(row => row.Id == id)
            .Select(row => new { row.JobType, row.EntityType, row.EntityId,
                PayloadJson = row.JobType == ExecutionQueueTypes.ScheduledJob ? row.PayloadJson : "{}" })
            .SingleOrDefaultAsync(ct);
        if (item is null) return false;
        if (string.Equals(item.JobType, ExecutionQueueTypes.ReportGeneration, StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.Equals(item.JobType, ExecutionQueueTypes.ScheduledJob, StringComparison.OrdinalIgnoreCase)
            || item.EntityType != nameof(ScheduledJob) || item.EntityId is not long scheduledId) return false;
        ScheduledReportClosurePayload? payload;
        try { payload = JsonSerializer.Deserialize<ScheduledReportClosurePayload>(item.PayloadJson, ReportClosureJson); }
        catch (JsonException) { return false; }
        if (payload?.ScheduledJobId != scheduledId) return false;
        // El payload sólo debe coincidir con la referencia; la autoridad del tipo
        // Report es la programación persistida. Ante una duda se conserva el cierre protegido.
        var kind = await _db.ScheduledJobs.AsNoTracking().Where(job => job.Id == scheduledId)
            .Select(job => job.JobType).SingleOrDefaultAsync(ct);
        return string.Equals(kind, "Report", StringComparison.OrdinalIgnoreCase);
    }
}
