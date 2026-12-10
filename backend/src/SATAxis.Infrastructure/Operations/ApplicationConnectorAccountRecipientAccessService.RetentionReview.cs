using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private async Task<ExecutionQueueItem?> FindRecipientRetentionReviewOriginAsync(long recipientId, long connectorId, CancellationToken ct)
    {
        var origins = await (from queue in ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            join task in _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters() on queue.EntityId equals (long?)task.Id
            where !queue.IsDeleted && !task.IsDeleted && queue.EntityType == nameof(AccessRemediationTask)
                && queue.JobType == ExecutionQueueTypes.AccessRemediationExecution
                && task.ApplicationConnectorAccountRecipientId == recipientId
                && task.RemediationType == AccessRemediationTypes.RecipientClosureVerification
                && task.Status == AccessRemediationStatuses.Verified && queue.ParentExecutionQueueItemId.HasValue
            orderby queue.Id descending
            select queue.ParentExecutionQueueItemId!.Value).Distinct().ToArrayAsync(ct);
        foreach (var origin in origins)
            if (await AccountRecipientRetentionReviewService.AuthorizedOriginAsync(_db, origin, recipientId, connectorId, ct) is { } authorized)
                return authorized;
        return null;
    }

    public async Task<RecipientRetentionReviewPageResult> ReviewUnusedRecipientsPageAsync(
        ExecutionQueueItemDto execution, CancellationToken ct = default)
    {
        var work = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [execution.Id]).AsNoTracking().SingleAsync(ct);
        var checkpoint = RequireRetentionReview(work, execution);
        var ids = await _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id > checkpoint.Cursor && x.Id <= checkpoint.MaximumRecipientId
                && (!x.IsDeleted || x.DeletedAt >= work.CreatedAt)
                && checkpoint.ConnectorIds.Contains(x.BusinessApplicationConnector.ConnectorId))
            .OrderBy(x => x.Id).Select(x => x.Id).Take(25).ToArrayAsync(ct);
        foreach (var id in ids)
        {
            checkpoint = await SataxisEfTransaction.ExecuteAsync<RecipientRetentionReviewCheckpoint>(_db, async (CancellationToken token) =>
            {
                // Reservar antes de leer filas de negocio evita invertir el orden de
                // bloqueo de las operaciones del modelo. Otra entrega puede haber
                // confirmado este vínculo mientras se esperaba la reserva.
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, token);
                var current = RequireRetentionReview(await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [execution.Id])
                    .AsNoTracking().SingleAsync(token), execution);
                if (current.Cursor >= id) return current;
                checkpoint = current;
                var link = await _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
                    .Include(x => x.BusinessApplicationConnector).ThenInclude(x => x.BusinessApplication)
                    .Include(x => x.AccountTechnicalConnection).ThenInclude(x => x.Account)
                    .Include(x => x.AccountTechnicalConnection).ThenInclude(x => x.Connector)
                    .SingleAsync(x => x.Id == id, token);
                var retired = await TryCloseUnusedRecipientAsync(id, token, execution.Id, execution.Id);
                var omitted = !retired && link.IsDeleted;
                var pending = !retired && await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
                    .AnyAsync(x => !x.IsDeleted && x.ApplicationConnectorAccountRecipientId == id
                        && x.RemediationType == AccessRemediationTypes.RecipientClosureVerification
                        && x.Status == AccessRemediationStatuses.PendingExecution
                        && _db.ExecutionQueueItems.Any(child => child.ParentExecutionQueueItemId == execution.Id
                            && child.EntityType == nameof(AccessRemediationTask) && child.EntityId == x.Id
                            && child.RequestSource == "SATAxis.VerificacionCierreReceptor"), token);
                var reason = retired ? "Se retiró el vínculo; Cuenta e identidad externa conservadas."
                    : pending ? "El vínculo espera la consulta de sus accesos registrados."
                    : await DescribeRetainedRecipientAsync(link, token);
                var account = link.AccountTechnicalConnection.Account!;
                _db.ExecutionQueueItemLogs.Add(new()
                {
                    ExecutionQueueItemId = execution.Id, Level = retired ? "Information" : "Warning",
                    Message = $"Revisión de {account.Username} · {link.BusinessApplicationConnector.BusinessApplication.Name} · {link.AccountTechnicalConnection.Connector!.Name}: {reason}",
                    DetailsJson = JsonSerializer.Serialize(new RecipientRetentionReviewEntry(AccountRecipientRetentionReviewService.EntryId(execution.PublicId, id),
                        account.PublicId, account.Username, link.BusinessApplicationConnector.BusinessApplication.PublicId,
                        link.BusinessApplicationConnector.BusinessApplication.Name, link.AccountTechnicalConnection.Connector!.PublicId,
                        link.AccountTechnicalConnection.Connector!.Name, retired ? "Retired" : omitted ? "Omitted" : pending ? "PendingVerification" : "Retained", reason),
                        new JsonSerializerOptions(JsonSerializerDefaults.Web))
                });
                var next = checkpoint with { Cursor = id, Reviewed = checkpoint.Reviewed + 1,
                    Retired = checkpoint.Retired + (retired ? 1 : 0),
                    Retained = checkpoint.Retained + (!retired && !pending && !omitted ? 1 : 0),
                    Omitted = checkpoint.Omitted + (omitted ? 1 : 0),
                    PendingVerification = checkpoint.PendingVerification + (pending ? 1 : 0) };
                await _db.SaveChangesAsync(token);
                // Escritura breve, condicionada al dueño/intento. No seguir la fila operativa
                // durante el cálculo o las reservas: el heartbeat usa otra conexión.
                var currentResult = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [execution.Id]).AsNoTracking()
                    .Select(x => x.ResultJson).SingleAsync(token);
                var changed = await _db.ExecutionQueueItems.Where(x => x.Id == execution.Id
                        && x.Status == ExecutionQueueStatuses.Running && x.Attempts == execution.Attempts
                        && x.LockedByWorkerName == execution.LockedByWorkerName
                        && !x.CancelRequested && !x.PauseRequested)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.ResultJson, next.Write(currentResult)), token);
                if (changed != 1) throw new InvalidOperationException("La revisión perdió su reserva o recibió una solicitud de interrupción.");
                return next;
            }, ct, IsolationLevel.Serializable);
        }
        return new(ids.Length == 25, checkpoint.Reviewed, checkpoint.Retired,
            checkpoint.Retained, checkpoint.PendingVerification, checkpoint.Write("{}"));
    }

    private static RecipientRetentionReviewCheckpoint RequireRetentionReview(ExecutionQueueItem work, ExecutionQueueItemDto execution)
    {
        var checkpoint = RecipientRetentionReviewCheckpoint.Read(work.ResultJson);
        if (work.JobType != ExecutionQueueTypes.AccountRecipientRetentionReview || work.RequestSource != "SATAxis.RevisionVinculos"
            || work.Status != ExecutionQueueStatuses.Running || work.Attempts != execution.Attempts
            || work.CancelRequested || work.PauseRequested
            || work.LockedByWorkerName != execution.LockedByWorkerName
            || checkpoint is null || checkpoint.RequestId != work.PublicId)
            throw new InvalidOperationException("La revisión no conserva su autorización o reserva de ejecución.");
        return checkpoint;
    }

    private async Task<string> DescribeRetainedRecipientAsync(ApplicationConnectorAccountRecipient link, CancellationToken ct)
    {
        if (link.IsDeleted) return "El vínculo ya fue retirado.";
        if (link.Status == RecipientRetirementSnapshot.Retiring || link.RetirementSnapshotJson != "{}")
            return "El vínculo conserva una decisión de retiro explícito.";
        var target = link.BusinessApplicationConnector;
        var policy = await RecipientRetentionPolicyResolver.ReadAsync(_db, target.ConnectorId, ct);
        if (!policy.CanRetire) return policy.Error ?? "La regla vigente indica conservar el vínculo.";
        if (await NeedsRecipientAtAsync(link.PersonId, link.AccountTechnicalConnection.Account!, target, DateTimeOffset.UtcNow, ct))
            return "Existe acceso esperado o su cálculo todavía no está disponible.";
        if (await HasFutureRecipientNeedAsync(link.PersonId, link.AccountTechnicalConnection.Account!, target, DateTimeOffset.UtcNow, ct))
            return "La Cuenta está preparada para una necesidad futura.";
        if (await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
                && x.ApplicationConnectorAccountRecipientId == link.Id
                && x.Status != AccessRemediationStatuses.Verified && x.Status != AccessRemediationStatuses.Cancelled
                && x.Status != AccessRemediationStatuses.Rejected && x.Status != AccessRemediationStatuses.Closed, ct))
            return "Hay trabajos pendientes o fallidos que necesitan el vínculo.";
        if (await HasOtherRecipientBlockingOperationsAsync(link, link.AccountTechnicalConnection.Account!,
            link.AccountTechnicalConnection, target, null, ct))
            return "Otra operación del modelo o una lectura del Conector todavía necesita el vínculo.";
        return "No se acreditan todas las condiciones de identidad, ausencia física y operaciones necesarias para retirar el vínculo.";
    }
}
