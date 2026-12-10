using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Un lote real de solicitudes conserva sus miembros sin crear una tarea de espera.</summary>
internal static class CertificationExceptionBatchNotice
{
    private const string Stage = "ExceptionBatchNotice";
    private const string TaskKey = "exceptionBatchNoticeId";
    private sealed record State(Guid OperationId, Guid[] Tasks, Dictionary<long, string> Recipients, bool Completed = false,
        string LastResult = "", string StartedCycle = "");

    internal static async Task RegisterAsync(SataxisDbContext db, CertificationCampaignRun run, IReadOnlyCollection<Guid> taskIds,
        bool appliedChanges, CancellationToken ct)
    {
        if (NotificationPublicationScope.IsSuppressed || taskIds.Count == 0 && !appliedChanges) return;
        var ids = taskIds.Distinct().ToArray();
        var tasks = await ExecutionQueueDependencyQuery.ReadCommitted(db).Where(x => ids.Contains(x.PublicId)).ToArrayAsync(ct);
        if (tasks.Length != ids.Length || tasks.Any(x => x.EntityType != nameof(AccessPolicyException) || x.JobType != ExecutionQueueTypes.OperationalCatalogLifecycle))
            throw new InvalidOperationException("El lote no conserva sus solicitudes de Excepción exactas.");
        var recipients = await CatalogResponsibilityNotice.ForPeopleAsync(db,
            run.OwnerPersonIdSnapshot.HasValue ? [(run.OwnerPersonIdSnapshot.Value, "Responsable de la ejecución de Certificación")] : [], ct);
        if (db.CurrentActorId.HasValue) recipients.TryAdd(db.CurrentActorId.Value, "Solicitante del lote de Excepciones");
        foreach (var task in tasks)
        {
            if (task.RequestedBySysUserId.HasValue) CatalogResponsibilityNotice.Merge(recipients, new() { [task.RequestedBySysUserId.Value] = "Solicitante del lote de Excepciones" });
            var exception = await db.AccessPolicyExceptions.SingleAsync(x => x.Id == task.EntityId, ct);
            CatalogResponsibilityNotice.Merge(recipients, await AccessExceptionCatalogNotice.RecipientsAsync(db, exception, ct));
        }
        var state = new State(Guid.NewGuid(), ids, recipients, Completed: ids.Length == 0);
        var marker = new CertificationCampaignEvent { CertificationCampaignId = run.CertificationCampaignId, CertificationCampaignRunId = run.Id,
            Stage = Stage, Message = "Se registró el alcance del lote de Excepciones de esta ejecución.", DetailsJson = JsonSerializer.Serialize(state) };
        db.CertificationCampaignEvents.Add(marker);
        foreach (var task in tasks)
        {
            var json = JsonNode.Parse(task.PayloadJson)!.AsObject(); json[TaskKey] = state.OperationId.ToString("D"); task.PayloadJson = json.ToJsonString();
        }
        if (ids.Length == 0)
            await RegisteredRunNotice.PublishBatchAsync(db, state.OperationId, run, "result", false,
                "Excepciones vigentes aplicadas a los hallazgos",
                "Se aplicaron las Excepciones ya vigentes a los hallazgos seleccionados. No se ejecutaron accesos físicos.", recipients, ct);
        await db.SaveChangesAsync(ct);
        if (ids.Length > 0)
        {
            await RefreshAsync(db, tasks, ct);
            await db.SaveChangesAsync(ct);
        }
    }

    internal static async Task<bool> OwnsAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        var id = ReadId(task);
        if (!id.HasValue) return false;
        var marker = await ReadMarkerAsync(db, id.Value, ct);
        return marker is not null && Read(marker).Tasks.Contains(task.PublicId);
    }

    internal static async Task RefreshAsync(SataxisDbContext db, IEnumerable<ExecutionQueueItem> affected, CancellationToken ct)
    {
        foreach (var id in affected.Select(ReadId).OfType<Guid>().Distinct().Order())
        {
            if (db.Database.CurrentTransaction is not null)
                await RegistrationSqlLock.AcquireAsync(db, "SATAxis.ExceptionBatchNotice:" + id.ToString("D"), ct);
            var marker = await ReadMarkerAsync(db, id, ct);
            if (marker is null) continue;
            if (db.Entry(marker).State == EntityState.Unchanged) await db.Entry(marker).ReloadAsync(ct);
            var state = Read(marker);
            if (state.Completed) continue;
            if (db.DeferOrganizationalResults)
            {
                foreach (var sourceId in state.Tasks) db.DeferredOrganizationalResultTasks.Add(sourceId);
                continue;
            }
            var roots = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().Where(x => state.Tasks.Contains(x.PublicId)).ToArrayAsync(ct);
            if (roots.Length != state.Tasks.Length || roots.Any(x => x.IsDeleted))
                throw new InvalidOperationException("El lote no conserva todas sus solicitudes registradas.");
            roots = roots.Select(root => db.ExecutionQueueItems.Local.FirstOrDefault(x => x.Id == root.Id) ?? root).ToArray();
            var run = await db.CertificationCampaignRuns.IgnoreQueryFilters().SingleAsync(x => x.Id == marker.CertificationCampaignRunId, ct);
            var startCycle = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
                string.Join("|", roots.OrderBy(x => x.Id).Select(x => x.PublicId + ":" + ProcessNoticeCycle.Key(x))))));
            var started = roots.Any(x => x.Status == ExecutionQueueStatuses.Running && x.StartedAt.HasValue)
                || roots.All(x => x.Status is ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Rejected or ExecutionQueueStatuses.Cancelled)
                    && roots.Any(x => x.StartedAt.HasValue);
            if (started && state.StartedCycle != startCycle)
            {
                await RegisteredRunNotice.PublishBatchAsync(db, id, run,
                    state.StartedCycle.Length == 0 ? "started" : "started:" + startCycle, true,
                    "Lote de Excepciones de Certificación: iniciado",
                    $"Comenzó la ejecución real del lote de {roots.Length} solicitudes. Su resultado espera la aplicación y las consecuencias de su alcance.", state.Recipients, ct);
                state = state with { StartedCycle = startCycle };
                marker.DetailsJson = JsonSerializer.Serialize(state);
            }
            var scopes = new List<OrganizationalNoticeService.BusinessScope>();
            foreach (var root in roots.OrderBy(root => root.Id))
                scopes.Add(await OrganizationalNoticeService.ReadBusinessScopeAsync(db,
                    db.ExecutionQueueItems.Local.FirstOrDefault(x => x.Id == root.Id) ?? root, [], ct));
            if (scopes.Any(x => x.Pending)) continue;
            var failed = scopes.Count(x => x.Outcome == ExecutionQueueStatuses.Failed);
            var rejected = scopes.Count(x => x.Outcome == ExecutionQueueStatuses.Rejected);
            var cancelled = scopes.Count(x => x.Outcome == ExecutionQueueStatuses.Cancelled);
            var outcome = failed > 0 ? "Failed" : rejected > 0 ? "Rejected" : cancelled > 0 ? "Cancelled" : "Completed";
            if (!await OperationFinalNotice.CanPublishAsync(db, id, outcome, scopes.Any(x => x.Warnings), ct)) continue;
            var result = outcome + ":1";
            await RegisteredRunNotice.PublishBatchAsync(db, id, run, "result:" + result, false,
                SATAxis.Application.Notifications.NotificationEventTitles.Process("Lote de Excepciones de Certificación", null, false,
                    outcome, scopes.Any(x => x.Warnings), feminine: false,
                    partialCancellation: cancelled > 0 && !roots.All(x => x.Status == ExecutionQueueStatuses.Cancelled)),
                $"Solicitudes: {roots.Length}; correctas: {scopes.Count(x => x.Outcome == "Completed")}; con error: {failed}; rechazadas: {rejected}; canceladas: {cancelled}. No queda trabajo causal ni verificación pendiente; no acredita accesos fuera de este lote.",
                state.Recipients, ct, failed > 0 ? "Error" : rejected + cancelled > 0 || scopes.Any(x => x.Warnings) ? "Warning" : "Success");
            marker.DetailsJson = JsonSerializer.Serialize(state with { Completed = outcome == "Completed", LastResult = result });
            if (outcome == "Completed" && !scopes.Any(x => x.Warnings))
            {
                var key = $"{RegisteredRunNotice.Prefix}{id:D}:result:{result}";
                var evidence = db.NotificationOccurrences.Local.FirstOrDefault(x => x.EventKey == key)
                    ?? await db.NotificationOccurrences.SingleAsync(x => x.EventKey == key, ct);
                await NotificationFollowUpPersistence.RegisteredResultAsync(db, evidence, ct);
            }
        }
    }

    private static State Read(CertificationCampaignEvent marker) => JsonSerializer.Deserialize<State>(marker.DetailsJson)
        ?? throw new InvalidOperationException("El lote no conserva su contexto de avisos.");
    private static async Task<CertificationCampaignEvent?> ReadMarkerAsync(SataxisDbContext db, Guid id, CancellationToken ct)
        => (await db.CertificationCampaignEvents.Where(x => x.Stage == Stage && x.DetailsJson.Contains(id.ToString("D"))).ToArrayAsync(ct))
            .SingleOrDefault(x => Read(x).OperationId == id);
    private static Guid? ReadId(ExecutionQueueItem task)
    {
        if (task.EntityType != nameof(AccessPolicyException) || task.JobType != ExecutionQueueTypes.OperationalCatalogLifecycle) return null;
        using var json = JsonDocument.Parse(task.PayloadJson);
        return json.RootElement.TryGetProperty(TaskKey, out var value) && value.TryGetGuid(out var id) ? id : null;
    }
}
