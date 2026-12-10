using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal sealed record RelatedOperationSubject(long OwnerId, string EntityType, long EntityId,
    Guid? PublicId, string TypeLabel, string Label)
{
    public long? OnlyTaskId { get; init; }
    public string? CompactLabel { get; init; }
    // Sólo los productores que comprobaron un contexto compartido pueden especializar esta restricción.
    public bool? CanManageFromContext { get; init; }
}

/// <summary>Resume vínculos explícitos por lotes, conservando la solicitud original y su ascendencia.</summary>
internal static class RelatedOperationSummaryQuery
{
    private static readonly string[] DefaultOperationalJobs = [
        ExecutionQueueTypes.AccessModelPersonReconciliation,
        ExecutionQueueTypes.ConnectorRead, ExecutionQueueTypes.CertificationCampaign,
        ExecutionQueueTypes.ReportGeneration, ExecutionQueueTypes.ScheduledJob,
        CertificationCampaignQueueJobTypes.Execute, CertificationCampaignQueueJobTypes.RetryFailedSources,
        CertificationCampaignQueueJobTypes.RemediateRun];

    // Sólo descarta sujetos que nunca podrían participar en este proyector.
    // No filtrar por estado: un padre cerrado todavía puede consolidar hijos.
    internal static IQueryable<ExecutionQueueItem> TasksForSubjects(SataxisDbContext db, string entityType)
    {
        var jobs = GovernedExecutionQueueJobTypes.All.Concat(DefaultOperationalJobs).ToArray();
        return ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
            .Where(task => !task.IsDeleted && task.EntityType == entityType && task.EntityId.HasValue
                && EF.Constant(jobs).Contains(task.JobType));
    }

    internal static async Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> LoadAsync(
        SataxisDbContext db, string ownerType, IReadOnlyCollection<RelatedOperationSubject> subjects, CancellationToken ct,
        bool includeOperationalJobs = false, bool includeFailedOperationalJobs = false,
        IReadOnlyCollection<string>? operationalJobTypes = null, IReadOnlyCollection<long>? ownProjectedOwners = null)
    {
        using var retained=ReportProjectionRetentionBudget.BeginIfNone();
        subjects = subjects.Where(subject => PendingOperationVisibilityPolicy.IncludesSubject(ownerType, subject)).ToArray();
        var supportedOperationalJobs = operationalJobTypes ?? DefaultOperationalJobs;
        var jobTypes = includeOperationalJobs ? GovernedExecutionQueueJobTypes.All.Concat(supportedOperationalJobs).ToArray()
            : GovernedExecutionQueueJobTypes.All.ToArray();
        var byEntity = subjects.DistinctBy(subject => (subject.OwnerId, subject.EntityType, subject.EntityId, subject.OnlyTaskId))
            .ToLookup(subject => (subject.EntityType, subject.EntityId));
        // Combine conserva primero la proyección propia. Si este propietario no
        // tiene ningún sujeto relacionado, volver a proyectar sus mismos trabajos
        // gobernados sólo genera duplicados que después se descartan. Los trabajos
        // operativos siguen consultándose y los contextos mixtos conservan todo.
        var projectedOwners = ownProjectedOwners?.ToHashSet() ?? [];
        var ownOnly = subjects.GroupBy(subject => subject.OwnerId)
            .Where(group => projectedOwners.Contains(group.Key) && group.All(subject => subject.EntityType == ownerType
                && subject.EntityId == subject.OwnerId && !subject.OnlyTaskId.HasValue))
            .Select(group => group.Key).ToArray();
        var result = new Dictionary<long, Dictionary<Guid, GovernedOperationSummaryDto>>();
        foreach (var family in subjects.GroupBy(subject => subject.EntityType))
        {
            var ids = family.Select(subject => subject.EntityId).Distinct().ToArray();
            var query = ExecutionQueueDependencyQuery.ReadCommittedForEntities(db, family.Key, ids)
                // Es un catálogo pequeño y fijo del programa. OPENJSON de estos
                // tipos dentro del loop del plan se repetía por cada raíz candidata.
                .IgnoreQueryFilters().AsNoTracking().Where(task => !task.IsDeleted && EF.Constant(jobTypes).Contains(task.JobType));
            if (family.Key == ownerType && ownOnly.Length > 0)
            {
                var governedJobs = GovernedExecutionQueueJobTypes.All.ToArray();
                query = query.Where(task => !ownOnly.Contains(task.EntityId!.Value) || !EF.Constant(governedJobs).Contains(task.JobType));
            }
            var unrestricted = family.Where(subject => !subject.OnlyTaskId.HasValue)
                .Select(subject => subject.EntityId).Distinct().ToArray();
            if (ids.Except(unrestricted).Any())
            {
                var taskIds = family.Where(subject => subject.OnlyTaskId.HasValue)
                    .Select(subject => subject.OnlyTaskId!.Value).Distinct().ToArray();
                query = query.Where(task => unrestricted.Contains(task.EntityId!.Value) || taskIds.Contains(task.Id));
            }
            if (!db.Database.IsSqlServer())
            {
                await AddWindowAsync(await query.ToArrayAsync(ct));
                continue;
            }
            long? cursor = null;
            var size = 512;
            while (true)
            {
                using var budget = ReportReadBudget.Begin();
                ExecutionQueueItem[] tasks;
                long[] windowIds;
                try
                {
                    var window = query;
                    if (cursor.HasValue) { var before = cursor.Value; window = window.Where(task => task.Id < before); }
                    windowIds = await window.OrderByDescending(task => task.Id).Select(task => task.Id).Take(size).ToArrayAsync(ct);
                    if (windowIds.Length == 0) break;
                    var byId = (await ExecutionQueueDependencyQuery.ReadCommittedForIds(db,windowIds).AsNoTracking()
                        .IgnoreQueryFilters().ToArrayAsync(ct)).ToDictionary(task => task.Id);
                    tasks = windowIds.Where(byId.ContainsKey).Select(id => byId[id]).Where(task => !task.IsDeleted).ToArray();
                    await AddWindowAsync(tasks);
                }
                catch (InvalidOperationException) when (budget.WindowExceeded && size > 1)
                { size = Math.Max(1, size / 2); continue; }
                cursor = windowIds[^1];
                if (windowIds.Length < size) break;
                if (budget.HasSpareCapacity) size = Math.Min(4096,size * 2);
            }
        }
        return result.ToDictionary(pair => pair.Key,
            pair => (IReadOnlyList<GovernedOperationSummaryDto>)Order(pair.Value.Values));

        async Task AddWindowAsync(IReadOnlyCollection<ExecutionQueueItem> tasks)
        {
            if (tasks.Count == 0) return;
            // Resolver ascendencia por ventana conserva la misma raiz contextual sin retener toda la historia.
            var ancestors = await GovernedOperationSummaryQuery.WithAncestorsAsync(db, tasks, ct);
            var snapshotIds = tasks.Select(task => task.Id)
                .Concat(ancestors.Values.Where(task => jobTypes.Contains(task.JobType)).Select(task => task.Id))
                .Distinct().ToArray();
            var snapshots = await GovernedOperationSummaryQuery.ForTasksAsync(db,
                snapshotIds, includeTrackedChanges: false, ct,
                loadedTasks: ancestors.Values.Where(task => jobTypes.Contains(task.JobType)).ToArray(), summaryOnly: true);
            var visible = snapshots.Where(row => GovernedOperationSummaryFactory.ShouldExpose(row.Summary)
                    || includeFailedOperationalJobs && row.Summary.AdministrativeClosure is null && row.Summary.OperationalRecovery is null
                        && !GovernedExecutionQueueJobTypes.Contains(row.Task.JobType)
                        && (row.Task.Status == ExecutionQueueStatuses.Failed || row.Summary.ChildSummary.Failed > 0))
                .ToDictionary(row => row.Task.Id, row => row.Summary);
            var contextRequirements = new Dictionary<long, IReadOnlyList<ModelChangeApprovalRequirement>>();
            foreach (var task in tasks)
            {
                foreach (var subject in byEntity[(task.EntityType, task.EntityId!.Value)]
                    .Where(subject => !subject.OnlyTaskId.HasValue || subject.OnlyTaskId == task.Id))
                {
                    var root = VisibleRoot(task, ownerType, subject.OwnerId, ancestors, byEntity, jobTypes,
                        includeFailedOperationalJobs ? visible : null);
                    if (root is null || !visible.TryGetValue(root.Id, out var operation)) continue;
                    var rootSubject = byEntity[(root.EntityType, root.EntityId!.Value)]
                        .Where(item => item.OwnerId == subject.OwnerId && (!item.OnlyTaskId.HasValue || item.OnlyTaskId == root.Id))
                        .OrderByDescending(item => item.OnlyTaskId.HasValue).First();
                    if (!result.TryGetValue(subject.OwnerId, out var byTask)) result[subject.OwnerId] = byTask = [];
                    var operational = !GovernedExecutionQueueJobTypes.Contains(root.JobType);
                    if (!contextRequirements.TryGetValue(root.Id, out var requirements))
                        contextRequirements[root.Id] = requirements = GovernedOperationApprovalSummaryFactory.ReadRequirements(root.PayloadJson);
                    if (!PendingOperationVisibilityPolicy.IncludesRoot(ownerType, subject.OwnerId, root, requirements)) continue;
                    var presentationState = operational && root.Status == ExecutionQueueStatuses.Failed ? "RequiresAttention"
                        : operational && root.Status == ExecutionQueueStatuses.Paused ? "Paused"
                        : operational && root.Status == ExecutionQueueStatuses.Completed && operation.ChildSummary.Active > 0 ? "DerivedWorkRunning"
                        : operational && operation.ChildSummary.Failed > 0 ? "RequiresAttention" : operation.PresentationState;
                    var compactElementLabel = ResolveCompactElementLabel(rootSubject);
                    var relatedOperation=operation with { EntityId = rootSubject.PublicId,
                        CanManageFromContext = rootSubject.CanManageFromContext
                            ?? PendingOperationContextPolicy.CanManageRelated(ownerType, subject.OwnerId, root, requirements),
                        ElementTypeLabel = rootSubject.TypeLabel, ElementLabel = rootSubject.Label,
                        CompactElementLabel = compactElementLabel ?? operation.CompactElementLabel,
                        CompactSummary = operation.CompactSummary
                            ?? RelatedCompactSummary(compactElementLabel, presentationState),
                        TaskKind = operational ? "WorkerTask" : operation.TaskKind,
                        PresentationState = presentationState,
                        OperationLabel = operational ? root.JobType switch {
                            ExecutionQueueTypes.AccessModelPersonReconciliation => "Reconciliación de accesos",
                            ExecutionQueueTypes.ConnectorRead => "Lectura de Conector", ExecutionQueueTypes.ReportGeneration => "Generación de reporte",
                            ExecutionQueueTypes.ScheduledJob => "Ejecución de proceso", _ => "Ejecución de certificación" } : operation.OperationLabel,
                        Summary = operational && root.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation
                            ? root.Status == ExecutionQueueStatuses.Failed
                                ? "La reconciliación de accesos falló y bloquea nuevos cambios hasta resolverla o permitir nuevos cambios."
                                : "La reconciliación de accesos está en curso y bloquea temporalmente nuevos cambios."
                            : operational ? "" : operation.Summary,
                        OperationApprovals = operational ? [] : operation.OperationApprovals,
                        ActionLabel = operational ? root.JobType switch {
                            ExecutionQueueTypes.AccessModelPersonReconciliation => "Reconciliar accesos",
                            ExecutionQueueTypes.ConnectorRead => "Lectura", ExecutionQueueTypes.ReportGeneration => "Generación",
                            _ => "Ejecución" } : operation.ActionLabel };
                    if(!byTask.ContainsKey(operation.TaskId))
                    {
                        ReportProjectionRetentionBudget.Charge(relatedOperation);
                        byTask.Add(operation.TaskId,relatedOperation);
                    }
                }
            }
        }
    }

    private static string? ResolveCompactElementLabel(RelatedOperationSubject subject)
    {
        if (!string.IsNullOrWhiteSpace(subject.CompactLabel)) return subject.CompactLabel.Trim();
        if (string.IsNullOrWhiteSpace(subject.Label)) return null;
        return subject.Label.Split(" · ", 2, StringSplitOptions.TrimEntries)[0];
    }

    private static string? RelatedCompactSummary(string? elementLabel, string presentationState)
    {
        if (string.IsNullOrWhiteSpace(elementLabel)) return null;
        return presentationState switch
        {
            "RequiresAttention" or "Failed" => $"Se requiere atención en {elementLabel}.",
            "PendingApproval" => $"Hay una solicitud pendiente de aprobación sobre {elementLabel}.",
            "WaitingManual" => $"Hay un cambio aprobado pendiente de envío sobre {elementLabel}.",
            "DerivedWorkRunning" or "Running" or "InProgress" => $"Hay una operación en curso sobre {elementLabel}.",
            "Paused" => $"La operación sobre {elementLabel} está pausada.",
            _ => $"Hay actividad operativa pendiente sobre {elementLabel}."
        };
    }

    internal static IReadOnlyList<GovernedOperationSummaryDto> Combine(
        IReadOnlyList<GovernedOperationSummaryDto> own, IReadOnlyList<GovernedOperationSummaryDto>? related)
        => Order(own.Concat(related ?? []).DistinctBy(operation => operation.TaskId));

    private static GovernedOperationSummaryDto[] Order(IEnumerable<GovernedOperationSummaryDto> operations)
        => operations.OrderBy(GovernedOperationPresentation.Priority).ThenByDescending(operation => operation.EntitySequence)
            .ThenByDescending(operation => operation.RequestedAt).ThenBy(operation => operation.TaskId).ToArray();

    private static ExecutionQueueItem? VisibleRoot(ExecutionQueueItem task, string ownerType, long ownerId,
        IReadOnlyDictionary<long, ExecutionQueueItem> ancestors,
        ILookup<(string EntityType, long EntityId), RelatedOperationSubject> subjects, IReadOnlyCollection<string> jobTypes,
        IReadOnlyDictionary<long, GovernedOperationSummaryDto>? visibleParents)
    {
        var visited = new HashSet<long> { task.Id };
        var taskSelectedWithoutRestriction = task.EntityId.HasValue
            && subjects[(task.EntityType, task.EntityId.Value)]
                .Any(item => item.OwnerId == ownerId && !item.OnlyTaskId.HasValue);
        while (task.ParentExecutionQueueItemId is { } parentId && visited.Add(parentId)
            && ancestors.TryGetValue(parentId, out var parent) && !parent.IsDeleted
            && jobTypes.Contains(parent.JobType))
        {
            var parentSelected = parent.EntityId.HasValue && subjects[(parent.EntityType, parent.EntityId.Value)]
                .Any(item => item.OwnerId == ownerId && (!item.OnlyTaskId.HasValue || item.OnlyTaskId == parent.Id));
            if (visibleParents is not null && GovernedExecutionQueueJobTypes.Contains(parent.JobType)
                && visibleParents.ContainsKey(parent.Id) && (parentSelected || taskSelectedWithoutRestriction)) return null;
            if (parent.EntityType == ownerType && parent.EntityId == ownerId)
                // Un padre que ya no se muestra no puede ocultar el trabajo operativo fallido del proceso.
                // Tampoco puede ocultarlo si el contexto actual seleccionó sólo la tarea hija.
                return visibleParents is not null && (!visibleParents.ContainsKey(parent.Id)
                    || !parentSelected && !taskSelectedWithoutRestriction) ? task : null;
            if (!parentSelected) break;
            task = parent;
        }
        return task;
    }
}
