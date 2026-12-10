using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class NotificationEventStateQuery
{
    internal static async Task<IReadOnlyDictionary<Guid, NotificationEventStateDto>> ReadAsync(
        SataxisDbContext db, IReadOnlyCollection<NotificationOccurrence> occurrences, CancellationToken ct)
    {
        var reasonNotices = occurrences.Where(x => x.Kind == AccessRemediationReasonPending.NotificationKind).ToArray();
        var reasonStates = await ReadAccessReasonStatesAsync(db, reasonNotices, ct);
        var organizationalStates = await ReadOrganizationalStatesAsync(db, occurrences, ct);
        var workflowIds = occurrences.Where(x => x.Kind == "ApprovalPending" && x.ApprovalWorkflowId.HasValue)
            .Select(x => x.ApprovalWorkflowId!.Value).Distinct().ToArray();
        if (workflowIds.Length == 0)
        {
            var states = occurrences.ToDictionary(x => x.PublicId, x => x.Kind == "ApprovalPending" ? Unavailable()
                : organizationalStates.GetValueOrDefault(x.PublicId) ?? reasonStates.GetValueOrDefault(x.PublicId) ?? HistoricalState(x));
            await NotificationFollowUpQuery.ApplyAsync(db, occurrences, states, ct);
            return states;
        }
        var workflows = await db.ApprovalWorkflows.AsNoTracking()
            .Where(x => workflowIds.Contains(x.PublicId)).ToDictionaryAsync(x => x.PublicId, ct);
        var internalIds = workflows.Values.Select(x => x.Id).ToArray();
        var decisions = await db.ApprovalWorkflowDecisions.AsNoTracking()
            .Where(x => internalIds.Contains(x.ApprovalWorkflowId)).ToListAsync(ct);
        var modelIds = workflows.Values.Where(x => x.SourceType == "Model").Select(x => x.SourceId).ToArray();
        var models = await ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
            .Where(x => modelIds.Contains(x.PublicId)).Select(x => new { x.PublicId, x.Status, x.IsDeleted })
            .ToDictionaryAsync(x => x.PublicId, ct);
        var requestIds = workflows.Values.Where(x => x.SourceType == ModelChangeApprovalGate.RequestSource)
            .Select(x => x.SourceId).Distinct().ToArray();
        var pendingRequests = requestIds.Length == 0 ? new HashSet<Guid>()
            : (await db.ModelChangeRequests.AsNoTracking().Where(x => requestIds.Contains(x.PublicId)
                && x.Status == ModelChangeRequestStatuses.PendingApproval && x.ApprovalStatus == ModelChangeApprovalStatuses.Pending)
                .Select(x => x.PublicId).ToListAsync(ct)).ToHashSet();
        var accessIds = workflows.Values.Where(x => x.SourceType == "Access").Select(x => x.SourceId).ToArray();
        var accesses = await db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking()
            .Where(x => accessIds.Contains(x.PublicId)).Select(x => new { x.PublicId, x.Status, x.IsDeleted })
            .ToDictionaryAsync(x => x.PublicId, ct);
        var resourceAvailable = new Dictionary<Guid, bool>();
        foreach (var workflow in workflows.Values.Where(x => x.IsCurrent && x.Status == "Pending"))
            resourceAvailable[workflow.PublicId] = await NotificationResourceState.ExistsAsync(
                db, workflow.ResourceType, workflow.ResourceInternalId, workflow.ResourceId, ct);

        var result = new Dictionary<Guid, NotificationEventStateDto>();
        foreach (var occurrence in occurrences)
        {
            if (occurrence.Kind != "ApprovalPending")
            {
                result[occurrence.PublicId] = organizationalStates.GetValueOrDefault(occurrence.PublicId)
                    ?? reasonStates.GetValueOrDefault(occurrence.PublicId) ?? HistoricalState(occurrence);
                continue;
            }
            if (!occurrence.ApprovalWorkflowId.HasValue || !occurrence.ApprovalLevel.HasValue
                || !workflows.TryGetValue(occurrence.ApprovalWorkflowId.Value, out var workflow))
            {
                result[occurrence.PublicId] = Unavailable();
                continue;
            }
            var levelVotes = decisions.Where(x => x.ApprovalWorkflowId == workflow.Id && x.Level == occurrence.ApprovalLevel).OrderBy(x => x.Id).ToArray();
            var expected = workflow.Resolution is { } resolution && !resolution.RequiresAny(occurrence.ApprovalLevel.Value)
                ? resolution.Obligations.Count(x => x.Level == occurrence.ApprovalLevel) : 1;
            var decision = levelVotes.FirstOrDefault(x => x.Decision == "Rejected")
                ?? (levelVotes.Length == expected && expected > 0 ? levelVotes.Last() : null);
            // La decisión pertenece al nivel original y sigue siendo válida aunque otro nivel rechace o se reemplace el flujo.
            if (decision is not null)
            {
                var approved = decision.Decision == "Approved";
                result[occurrence.PublicId] = new(decision.Decision, approved ? "Nivel aprobado" : "Nivel rechazado",
                    approved ? "Success" : "Warning", $"Decisión del nivel {occurrence.ApprovalLevel} de esta solicitud.",
                    decision.DecidedAt, decision.Username);
                continue;
            }
            if (!workflow.IsCurrent)
            {
                result[occurrence.PublicId] = new("Superseded", "Versión anterior", "Information", "El flujo fue reemplazado. Este aviso ya no admite decisiones.");
                continue;
            }
            var model = models.GetValueOrDefault(workflow.SourceId);
            var access = accesses.GetValueOrDefault(workflow.SourceId);
            if (workflow.Status is "Cancelled" or "Rejected" || model?.Status == "Cancelled" || access?.Status == "Cancelled")
            {
                result[occurrence.PublicId] = new("Cancelled", "Cancelada", "Information", "La solicitud terminó sin una decisión en este nivel.");
                continue;
            }
            var sourcePending = workflow.SourceType switch
            {
                "Model" => model is { IsDeleted: false, Status: "Paused" },
                ModelChangeApprovalGate.RequestSource => pendingRequests.Contains(workflow.SourceId),
                "Access" => access is { IsDeleted: false, Status: "Created" or "PendingApproval" },
                _ => false
            };
            result[occurrence.PublicId] = workflow.Status == "Pending" && workflow.CurrentLevel == occurrence.ApprovalLevel
                && sourcePending && resourceAvailable.GetValueOrDefault(workflow.PublicId)
                ? new("Pending", "Pendiente de aprobación", "Attention", $"El nivel {occurrence.ApprovalLevel} todavía requiere una decisión. La posibilidad de decidir depende de sus permisos actuales.")
                : Unavailable();
        }
        await NotificationFollowUpQuery.ApplyAsync(db, occurrences, result, ct);
        return result;
    }

    private static async Task<Dictionary<Guid, NotificationEventStateDto>> ReadOrganizationalStatesAsync(
        SataxisDbContext db, IReadOnlyCollection<NotificationOccurrence> occurrences, CancellationToken ct)
    {
        var notices = occurrences.Where(OrganizationalNoticeMetadata.IsOrganizational)
            .Where(notice => notice.EventKey.EndsWith(":scheduled", StringComparison.Ordinal)
                || notice.EventKey.EndsWith(":effective", StringComparison.Ordinal)).ToArray();
        if (notices.Length == 0) return [];
        var sourceIds = notices.Select(notice => notice.SourceId).Distinct().ToArray();
        var tasks = await ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
            .Where(task => sourceIds.Contains(task.PublicId)).ToDictionaryAsync(task => task.PublicId, ct);
        var taskIds = tasks.Values.Select(task => task.Id).ToArray();
        var checkpoints = await db.AccessChangeEntitySnapshots.AsNoTracking()
            .Where(snapshot => taskIds.Contains(snapshot.ExecutionQueueItemId))
            .ToDictionaryAsync(snapshot => snapshot.ExecutionQueueItemId, snapshot => snapshot.ApplicationCheckpointJson, ct);
        var result = new Dictionary<Guid, NotificationEventStateDto>();
        foreach (var notice in notices)
        {
            if (!tasks.TryGetValue(notice.SourceId, out var task)) continue;
            var context = OrganizationalNoticeMetadata.ReadCheckpoint(checkpoints.GetValueOrDefault(task.Id))
                ?? OrganizationalNoticeMetadata.Read(task);
            if (context is null) continue;
            if (notice.EventKey.EndsWith(":scheduled", StringComparison.Ordinal))
                result[notice.PublicId] = new("Scheduled", "Programado", "Information",
                    "Se registró la programación de la operación. Su inicio y el resultado de sus accesos se informan en eventos separados.");
            else if (context.IsCancellation)
                result[notice.PublicId] = new("Cancelled", "Cancelado", "Information",
                    "Se canceló la programación. El resultado de cualquier limpieza o compensación de accesos se informa por separado.");
            else if (context.Action is "Move" or "Return")
                result[notice.PublicId] = new("Started", "Iniciado", "Information",
                    "En la fecha de este evento se aplicó el cambio de Unidad/Posición. El procesamiento de sus accesos tiene un resultado separado.");
        }
        return result;
    }

    private static async Task<Dictionary<Guid, NotificationEventStateDto>> ReadAccessReasonStatesAsync(
        SataxisDbContext db, NotificationOccurrence[] notices, CancellationToken ct)
    {
        if (notices.Length == 0) return [];
        var ids = notices.Select(x => x.SourceId).Distinct().ToArray();
        var tasks = await db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
            .Where(x => ids.Contains(x.PublicId)).ToDictionaryAsync(x => x.PublicId, ct);
        return notices.ToDictionary(x => x.PublicId, x => AccessReasonState(x, tasks.GetValueOrDefault(x.SourceId)));
    }

    private static NotificationEventStateDto AccessReasonState(NotificationOccurrence notice, AccessRemediationTask? task)
    {
        if (task is null || task.IsDeleted)
            return new("Unavailable", "Tarea no disponible", "Information", "La tarea de acceso ya no está disponible.");
        if (notice.EventKey != AccessRemediationReasonPending.EventKey(task))
            return new("Superseded", "Aviso anterior", "Information", "La tarea cambió desde que se emitió este aviso.");
        if (task.Status is AccessRemediationStatuses.Cancelled or AccessRemediationStatuses.Rejected or AccessRemediationStatuses.Closed)
            return new("Cancelled", "Tarea finalizada", "Information", "La tarea ya no requiere que se registre el Motivo.");
        if (AccessRemediationReasonPending.IsPending(task))
            return new("Pending", "Pendiente de Motivo", "Attention", "Registre el Motivo para iniciar la aprobación del cambio.");
        if (!string.IsNullOrWhiteSpace(task.Justification))
            return new("ReasonProvided", "Motivo registrado", "Success", "El Motivo ya está registrado en la tarea.");
        return new("Completed", "Motivo ya no requerido", "Information", "La tarea ya no requiere Motivo para continuar.");
    }

    private static NotificationEventStateDto Unavailable() => new("Unavailable", "No disponible", "Information",
        "Este aviso no tiene un nivel pendiente disponible. Consulte el estado de la solicitud.");

    internal static NotificationEventStateDto HistoricalState(NotificationOccurrence occurrence) => occurrence.Kind switch
    {
        CatalogModelNotice.StartedKind when IndependentProcessNotice.IsNotice(occurrence) || RegisteredRunNotice.IsNotice(occurrence)
            || occurrence.SourceType == CatalogModelNotice.SourceType && occurrence.ResourceType == nameof(SecurityMatrix) && CatalogModelNotice.IsCatalog(occurrence)
            => new("Started", "Iniciado", "Information", "El proceso comenzó. El inicio no acredita su resultado ni la ejecución física de accesos."),
        CatalogModelNotice.ControlKind when IndependentProcessNotice.IsNotice(occurrence)
            => occurrence.EventKey.EndsWith(":pause", StringComparison.Ordinal)
                ? new("Paused", "Pausado", "Information", "Pausa manual confirmada del proceso; no revierte efectos ni acredita su final.")
                : new("Resumed", "Pausa retirada", "Information", "Se retiró la pausa manual; no comienza otro intento."),
        CatalogModelNotice.AttentionKind when IndependentProcessNotice.IsNotice(occurrence)
            => new("RequiresAttention", "Requiere atención", "Warning", "El proceso conserva un bloqueo y trabajo pendiente; no es un resultado final."),
        CatalogModelNotice.StartedKind when ConnectorProcessNotice.IsNotice(occurrence)
            => new("Started", "Iniciado", "Information", "El proceso de Conector comenzó. Su resultado se informa al finalizar; el inicio no acredita captura completa ni cambios físicos de acceso."),
        CatalogModelNotice.Kind when LogicalAccountRequirementNotice.IsNotice(occurrence)
            => new("RequirementResolved", "Requisito de Cuenta cerrado", "Success", "La necesidad lógica quedó cerrada. Este resultado no acredita la ejecución física de sus accesos."),
        CatalogModelNotice.AttentionKind when CatalogModelNotice.IsCatalog(occurrence) || CatalogRequestAttentionNotice.IsNotice(occurrence)
            => new("RequiresAttention", "Requiere atención", "Warning", "Un bloqueo nuevo requiere revisión; la operación sigue pendiente y este aviso no acredita su final."),
        CatalogModelNotice.ControlKind when CatalogModelNotice.IsCatalog(occurrence) || CatalogControlNotice.IsRequestControl(occurrence)
            => occurrence.EventKey.Contains(":control:pause:", StringComparison.Ordinal)
            ? new("Paused", "Pausado", "Information", "Pausa manual confirmada de trabajo relacionado con este cambio; no demuestra reversión del modelo ni de efectos físicos.")
            : new("Resumed", "Pausa retirada", "Information", "Se retiró una pausa manual; el trabajo continuará según su programación y disponibilidad."),
        CatalogModelNotice.StartedKind when CatalogModelNotice.IsCatalog(occurrence)
            => new("Started", "Iniciado", "Information", "El cambio se aplicó; este hito conserva el inicio de sus consecuencias, cuyo resultado se informa por separado."),
        CatalogModelNotice.Kind when CatalogModelNotice.IsCatalog(occurrence) && occurrence.EventKey.Contains(":result:Cancelled:", StringComparison.Ordinal)
            => new("Cancelled", "Con cancelaciones", "Warning", "Se cancelaron trabajos del cambio; esto no acredita reversión de efectos físicos."),
        CatalogModelNotice.Kind when CatalogModelNotice.IsCatalog(occurrence) && occurrence.EventKey.Contains(":result:Rejected:", StringComparison.Ordinal)
            => new("Rejected", "Con rechazos", "Warning", "Se rechazaron trabajos derivados; el cambio aplicado conserva su historia."),
        CatalogModelNotice.Kind when IndependentProcessNotice.IsNotice(occurrence) && occurrence.EventKey.Contains(":Cancelled:", StringComparison.Ordinal)
            && !SATAxis.Application.Notifications.NotificationEventTitles.IsCancelled(occurrence.Title)
            => new("Cancelled", "Con cancelaciones", "Warning", "Se cancelaron trabajos del alcance; no se afirma la cancelación ni la reversión completa del proceso."),
        CatalogModelNotice.Kind when IndependentProcessNotice.IsNotice(occurrence) && occurrence.EventKey.Contains(":Rejected:", StringComparison.Ordinal)
            => new("Rejected", "Con rechazos", "Warning", "Se rechazaron trabajos del alcance; el proceso conserva sus demás efectos y su historia."),
        OrganizationalNoticeContext.Kind when OrganizationalNoticeMetadata.IsOrganizational(occurrence)
            && occurrence.EventKey.Contains(":result:", StringComparison.Ordinal) => OrganizationalNoticeMetadata.ResultOutcome(occurrence) switch
        {
            ExecutionQueueStatuses.Cancelled => new("Cancelled", "Con cancelaciones", "Warning", "Se cancelaron trabajos de este tramo; esto no acredita reversión de efectos físicos."),
            ExecutionQueueStatuses.Rejected => new("Rejected", "Con rechazos", "Warning", "Los trabajos de este tramo fueron rechazados; la vigencia del cambio conserva su propia historia."),
            ExecutionQueueStatuses.Failed => new("Failed", "Con errores", "Error", "Fallo técnico de este tramo. No hay una recuperación vinculada confirmada."),
            _ when occurrence.Severity == "Warning" => new("Warning", "Con advertencias", "Warning", "El resultado técnico conserva advertencias; no acredita recuperación completa de un fallo anterior."),
            _ => new("Completed", "Completado", "Success", "Final técnico de este tramo, sin cerrar los otros tramos del plan.")
        },
        OrganizationalNoticeContext.Kind when OrganizationalNoticeMetadata.IsOrganizational(occurrence)
            && occurrence.EventKey.Contains(":attention:", StringComparison.Ordinal)
            => new("RequiresAttention", "Requiere atención", "Warning", "El tramo conserva trabajo pendiente o evidencia técnica por resolver."),
        "ApprovalResolved" => occurrence.Severity == "Success"
            ? new("Approved", "Aprobada", "Success", "El flujo de aprobación finalizó. La ejecución del cambio tiene su propio resultado.")
            : new("Rejected", "Rechazada", "Warning", "El flujo de aprobación fue rechazado."),
        "ConnectorFailure" => new("Failed", "Error", "Error", "Fallo registrado en este intento. No hay una recuperación vinculada confirmada."),
        "ConnectorRecovery" => new("Recovered", "Recuperación confirmada", "Success", "Se confirmó la recuperación en este intento; no representa el estado permanente del conector."),
        "AccessExecutionResult" => occurrence.Severity switch
        {
            "Error" => new("Failed", "Ejecución con error", "Error", "Resultado de esta ejecución de acceso."),
            "Warning" => new("Warning", "Ejecución con advertencias", "Warning", "La ejecución no acredita por sí sola la verificación del acceso."),
            _ => new("Executed", "Ejecución registrada", "Information", "La ejecución no acredita por sí sola la verificación del acceso.")
        },
        "AccessVerificationResult" => occurrence.Severity switch
        {
            "Error" => new("Failed", "Verificación con error", "Error", "Resultado de esta verificación del acceso."),
            "Warning" => new("Warning", "Verificación con advertencias", "Warning", "Resultado de esta verificación del acceso."),
            "Success" => new("Verified", "Verificado", "Success", "Resultado de esta verificación del acceso."),
            _ => new("Recorded", "Verificación registrada", "Information", "Consulte el resultado de esta verificación.")
        },
        _ when SATAxis.Application.Notifications.NotificationEventTitles.IsCancelled(occurrence.Title)
            => new("Cancelled", "Cancelado", "Information", "Resultado de este intento del proceso."),
        _ => occurrence.Severity switch
        {
            "Success" => new("Completed", "Completado", "Success", "Resultado registrado para este intento; los intentos posteriores conservan sus propios eventos."),
            "Error" => new("Failed", "Error", "Error", "Fallo original. No hay una recuperación vinculada confirmada."),
            "Warning" => new("Warning", "Con advertencias", "Warning", "Consulte el resultado de este intento del proceso."),
            _ => new("Recorded", "Registrado", "Information", "Consulte el resultado del evento.")
        }
    };
}
