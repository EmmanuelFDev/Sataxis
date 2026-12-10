using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using System.Text.Json;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Registra una revisión autorizada; el guardado exterior confirma o revierte el conjunto.</summary>
internal static class AccountRecipientRetentionReviewService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    // Identifica un resultado dentro de la solicitud; no es un ID de receptor ni una autoridad editable.
    internal static Guid EntryId(Guid requestId, long recipientId) => new(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(requestId.ToString("D") + ":" + recipientId.ToString(System.Globalization.CultureInfo.InvariantCulture)))[..16]);

    internal static async Task CompleteChildAsync(SataxisDbContext db, long childId, CancellationToken ct)
    {
        var child = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [childId]).AsNoTracking().SingleOrDefaultAsync(ct);
        if (child?.RequestSource != "SATAxis.VerificacionCierreReceptor" || child.ParentExecutionQueueItemId is not long parentId
            || child.EntityType != nameof(AccessRemediationTask)
            || child.Status is not (ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled)) return;
        var task = await db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters().SingleAsync(x => x.Id == child.EntityId, ct);
        if (task.ApplicationConnectorAccountRecipientId is not long recipientId || task.ConnectorId is not long connectorId) return;
        var authorized = await AuthorizedOriginAsync(db, parentId, recipientId, connectorId, ct);
        if (authorized?.Status != ExecutionQueueStatuses.Completed) return;
        var link = await db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters().SingleAsync(x => x.Id == recipientId, ct);
        var selectionKey = EntryId(authorized.PublicId, recipientId).ToString("D");
        var previousJson = await db.ExecutionQueueItemLogs.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.ExecutionQueueItemId == parentId && x.DetailsJson.Contains(selectionKey))
            .OrderByDescending(x => x.Id).Select(x => x.DetailsJson).FirstOrDefaultAsync(ct);
        var previous = previousJson is null ? null : JsonSerializer.Deserialize<RecipientRetentionReviewEntry>(previousJson, Json);
        if (previous is null) return;
        var retiredByReview = link.IsDeleted && await db.AuditLogs.AsNoTracking().AnyAsync(x =>
            x.NewValuesJson.Contains(selectionKey) && x.NewValuesJson.Contains(authorized.PublicId.ToString("D")), ct);
        var failed = child.Status == ExecutionQueueStatuses.Failed || task.Status == AccessRemediationStatuses.Failed;
        var outcome = retiredByReview ? "Retired" : link.IsDeleted ? "Omitted" : failed ? "Failed" : "Retained";
        var reason = retiredByReview ? "Vínculo retirado después de verificar sus destinos registrados. Cuenta e identidad conservadas."
            : link.IsDeleted ? "El vínculo ya fue retirado por otra operación."
            : failed ? "La consulta falló. Se conserva el vínculo: " + task.ErrorMessage
            : child.Status == ExecutionQueueStatuses.Cancelled ? "La consulta fue cancelada; se conserva el vínculo."
            : "La revisión terminó sin retirar el vínculo: existe presencia, necesidad o una condición pendiente de cierre.";
        if (previous.Outcome == outcome && previous.Reason == reason) return;
        var root = await db.ExecutionQueueItems.SingleAsync(x => x.Id == parentId, ct);
        await db.Entry(root).ReloadAsync(ct);
        var checkpoint = RecipientRetentionReviewCheckpoint.Read(root.ResultJson)!;
        RecipientRetentionReviewCheckpoint Adjust(RecipientRetentionReviewCheckpoint value, string state, int delta) => state switch
        {
            "PendingVerification" => value with { PendingVerification = value.PendingVerification + delta },
            "Retired" => value with { Retired = value.Retired + delta },
            "Retained" => value with { Retained = value.Retained + delta },
            "Failed" => value with { Failed = value.Failed + delta },
            "Omitted" => value with { Omitted = value.Omitted + delta },
            _ => value
        };
        checkpoint = Adjust(Adjust(checkpoint, previous.Outcome, -1), outcome, 1);
        root.ResultJson = RecipientRetentionReviewResultStorage.Write(checkpoint, root.ResultJson);
        db.ExecutionQueueItemLogs.Add(new() { ExecutionQueueItemId = parentId, Level = failed ? "Error" : "Information",
            Message = $"Resultado de {previous.AccountName} · {previous.ApplicationName} · {previous.ConnectorName}: {reason}",
            DetailsJson = JsonSerializer.Serialize(previous with { Outcome = outcome, Reason = reason }, Json) });
        await db.SaveChangesAsync(ct);
    }

    internal static Task<RecipientRetentionReviewReceipt?> QueueAsync(SataxisDbContext db,
        IExecutionQueueService? queue, IReadOnlyCollection<long> connectors, CancellationToken ct, long? maximumRecipientId = null,
        long? requestedBySysUserId = null)
        => SataxisEfTransaction.ExecuteAsync(db, token => QueueCoreAsync(db, queue, connectors, maximumRecipientId, requestedBySysUserId, token), ct, System.Data.IsolationLevel.Serializable);

    private static async Task<RecipientRetentionReviewReceipt?> QueueCoreAsync(SataxisDbContext db,
        IExecutionQueueService? queue, IReadOnlyCollection<long> connectors, long? maximumRecipientId, long? requestedBySysUserId, CancellationToken ct)
    {
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
        if (connectors.Count == 0) return null;
        var maximum = await db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && (!maximumRecipientId.HasValue || x.Id <= maximumRecipientId.Value)
                && connectors.Contains(x.BusinessApplicationConnector.ConnectorId))
            .Select(x => (long?)x.Id).MaxAsync(ct);
        if (maximum is null) return null;
        if (queue is null) throw new InvalidOperationException("El servicio de revisión de vínculos no está disponible.");
        var work = await queue.EnqueueAsync(new(ExecutionQueueTypes.AccountRecipientRetentionReview,
            QueueName: ExecutionQueueNames.IamAccess, PayloadJson: "{}",
            RequestSource: "SATAxis.RevisionVinculos", MaxAttempts: 3), ct);
        var tracked = await db.ExecutionQueueItems.SingleAsync(x => x.Id == work.Id, ct);
        // El Worker carece de usuario de sesión. La tarea gobernada conserva al solicitante autorizado.
        if (requestedBySysUserId.HasValue) tracked.RequestedBySysUserId = requestedBySysUserId;
        tracked.ResultJson = new RecipientRetentionReviewCheckpoint(work.PublicId,
            connectors.Distinct().Order().ToArray(), maximum.Value,
            Total: await db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
                .CountAsync(x => !x.IsDeleted && x.Id <= maximum.Value
                    && connectors.Contains(x.BusinessApplicationConnector.ConnectorId), ct)).Write(tracked.ResultJson);
        await db.SaveChangesAsync(ct);
        return new(work.PublicId, work.Status);
    }

    internal static async Task<ExecutionQueueItem?> AuthorizedOriginAsync(SataxisDbContext db,
        long originId, long recipientId, long connectorId, CancellationToken ct)
    {
        var origin = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [originId]).AsNoTracking()
            .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == originId
                && x.JobType == ExecutionQueueTypes.AccountRecipientRetentionReview
                && x.RequestSource == "SATAxis.RevisionVinculos", ct);
        if (origin is null || origin.Status is not (ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Completed)) return null;
        var checkpoint = RecipientRetentionReviewCheckpoint.Read(origin.ResultJson);
        return checkpoint is not null && checkpoint.RequestId == origin.PublicId
            && recipientId <= checkpoint.MaximumRecipientId && checkpoint.ConnectorIds.Contains(connectorId) ? origin : null;
    }

    internal static async Task<long[]> InheritingConnectorsAsync(SataxisDbContext db, CancellationToken ct)
    {
        var result = new List<long>();
        long cursor = 0;
        while (true)
        {
            var page = await db.Connectors.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.Id > cursor).OrderBy(x => x.Id).Take(100)
                .Select(x => new { x.Id, x.OperationalConfigurationJson }).ToArrayAsync(ct);
            if (page.Length == 0) break;
            result.AddRange(page.Where(x => AccountRecipientRetentionPolicy.ReadConnectorMode(x.OperationalConfigurationJson)
                == AccountRecipientRetentionPolicy.Inherit).Select(x => x.Id));
            cursor = page[^1].Id;
        }
        return result.ToArray();
    }
}
