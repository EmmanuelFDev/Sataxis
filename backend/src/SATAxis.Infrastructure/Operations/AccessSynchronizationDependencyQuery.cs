using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal sealed record AccessSynchronizationDependency(long OriginId, bool ExplicitOrigin, long InternalTaskId, Guid TaskId,
    string TaskNumber, string Status, string Message);

/// <summary>Las consultas del paquete son las mismas al despachar, reintentar y reclamar una escritura.</summary>
internal static class AccessSynchronizationDependencyQuery
{
    internal const string ChangedQueryDestination = "La Cuenta receptora de esta consulta cambió. Solicite una sincronización nueva.";

    // La consulta conserva el destino aprobado. Un receptor agregado después no
    // convierte una consulta sin receptor en una consulta del vínculo nuevo.
    // También cubre resultados históricos sin un código de fallo tipado.
    internal static async Task<IReadOnlyDictionary<long, string>> ChangedQueryDestinationsAsync(
        SataxisDbContext db, IReadOnlyCollection<long> taskIds, CancellationToken ct)
    {
        if (taskIds.Count == 0) return new Dictionary<long, string>();
        var ids = await (from task in AccessRemediationDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            join identity in db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                on task.AccountTechnicalConnectionId equals (long?)identity.Id
            join recipient in db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
                on identity.Id equals recipient.AccountTechnicalConnectionId
            join binding in db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
                on recipient.BusinessApplicationConnectorId equals binding.Id
            where taskIds.Contains(task.Id) && !task.IsDeleted && !task.IsDryRunOnly
                && task.Status == AccessRemediationStatuses.Failed
                && task.RemediationType == "GovernedApplicationConnectorAccountRecipientSynchronization"
                && task.ApplicationConnectorAccountRecipientId == null
                && !identity.IsDeleted && task.AccountId == identity.AccountId && task.ConnectorId == identity.ConnectorId
                && !recipient.IsDeleted && recipient.Status == "Active" && recipient.PersonId == task.PersonId
                && !binding.IsDeleted && binding.BusinessApplicationId == task.BusinessApplicationId && binding.ConnectorId == task.ConnectorId
            select task.Id).Distinct().ToArrayAsync(ct);
        return ids.ToDictionary(id => id, _ => ChangedQueryDestination);
    }

    internal static async Task<IReadOnlyDictionary<long, IReadOnlyList<AccessSynchronizationDependency>>> ForTasksAsync(
        SataxisDbContext db, IReadOnlyCollection<long> taskIds, CancellationToken ct,
        IReadOnlyCollection<Guid>? recordedConsultationIds = null, IReadOnlyCollection<long>? explicitOriginCandidates = null)
    {
        if (taskIds.Count == 0) return new Dictionary<long, IReadOnlyList<AccessSynchronizationDependency>>();
        var remediations = AccessRemediationDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters();
        var origins = db.AccessRemediationTaskOrigins.AsNoTracking().IgnoreQueryFilters().Where(origin => !origin.IsDeleted);
        var taskOrigins = from task in remediations
            join origin in origins on task.Id equals origin.AccessRemediationTaskId
            join source in ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters() on origin.ExecutionQueueItemId equals source.Id
            where taskIds.Contains(task.Id) && !task.IsDeleted && !task.IsDryRunOnly && task.PersonId.HasValue
                && (task.TechnicalRoleId.HasValue || task.TechnicalPermissionId.HasValue)
                && !source.IsDeleted
            select new { task.Id, task.PersonId, OriginId = source.Id,
                ExplicitOrigin = source.JobType == ExecutionQueueTypes.AccessModelReconciliation
                    && source.EntityType == nameof(Person) && source.EntityId == task.PersonId
                    && source.RequestSource == ApplicationConnectorAccountRecipientAccessService.ExplicitSynchronizationSource };
        var consultations = from origin in origins
            join task in remediations on origin.AccessRemediationTaskId equals task.Id
            where !task.IsDeleted && !task.IsDryRunOnly
                && task.RemediationType == "GovernedApplicationConnectorAccountRecipientSynchronization"
            select new { OriginId = origin.ExecutionQueueItemId, task.PersonId, task.Id, task.PublicId, task.TaskNumber, task.Status, task.ErrorMessage };
        if (recordedConsultationIds is not null && explicitOriginCandidates is not null)
        {
            // Muchas tareas comparten origen y Persona. Buscar sus consultas una sola vez por ese par.
            var scopes = taskOrigins.Select(origin => new { origin.OriginId, origin.PersonId, origin.ExplicitOrigin }).Distinct();
            consultations = from scope in scopes
                join consultation in consultations on new { scope.OriginId, scope.PersonId } equals new { consultation.OriginId, consultation.PersonId }
                // El origen explícito tiene prioridad aunque su consulta no figure en el resultado histórico.
                where recordedConsultationIds.Contains(consultation.PublicId)
                    || scope.ExplicitOrigin && explicitOriginCandidates.Contains(scope.OriginId)
                select consultation;
        }
        var rows = await (from origin in taskOrigins
            join consultation in consultations on new { origin.OriginId, origin.PersonId } equals new { consultation.OriginId, consultation.PersonId }
            select new { origin.Id, origin.OriginId, origin.ExplicitOrigin,
                InternalTaskId = consultation.Id, consultation.PublicId, consultation.TaskNumber, consultation.Status, consultation.ErrorMessage })
            .Distinct().ToArrayAsync(ct);
        return rows.GroupBy(row => row.Id).ToDictionary(group => group.Key,
            group => (IReadOnlyList<AccessSynchronizationDependency>)group.Select(row => new AccessSynchronizationDependency(
                row.OriginId, row.ExplicitOrigin, row.InternalTaskId, row.PublicId, row.TaskNumber, row.Status, row.ErrorMessage)).ToArray());
    }

    internal static IReadOnlyList<AccessSynchronizationDependency> ForExecution(
        IReadOnlyList<AccessSynchronizationDependency> dependencies, long? parentId)
        => dependencies.Where(row => !parentId.HasValue || !dependencies.Any(candidate =>
                candidate.OriginId == parentId && candidate.ExplicitOrigin) || row.OriginId == parentId)
            .DistinctBy(row => row.TaskId).ToArray();

    internal static string? RetryBlockReason(IReadOnlyList<AccessSynchronizationDependency> dependencies)
    {
        var incomplete = dependencies.Where(row => row.Status != AccessRemediationStatuses.Verified)
            .DistinctBy(row => row.TaskId).ToArray();
        if (incomplete.Length == 0) return null;
        return $"La sincronización tiene {incomplete.Length} consulta(s) sin completar. Resuélvalas antes de reintentar. "
            + "Si cambió el destino, solicite una sincronización nueva.";
    }

    internal static IReadOnlyList<AccessSynchronizationPrerequisiteDto> ToPublic(IReadOnlyList<AccessSynchronizationDependency> dependencies)
        => dependencies.Where(row => row.Status != AccessRemediationStatuses.Verified).DistinctBy(row => row.TaskId)
            .Select(row => new AccessSynchronizationPrerequisiteDto(row.TaskId, row.TaskNumber, row.Status,
                ExecutionQueuePublicSerialization.SanitizeText(row.Message))).ToArray();
}
