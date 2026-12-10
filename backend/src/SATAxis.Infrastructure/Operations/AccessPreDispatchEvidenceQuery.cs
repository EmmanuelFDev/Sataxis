using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Comprueba tareas terminales sin inicio ni efectos; conserva los resultados históricos.</summary>
internal static class AccessPreDispatchEvidenceQuery
{
    internal static async Task<IReadOnlyDictionary<long, bool>> ForItemsAsync(
        SataxisDbContext db, IReadOnlyCollection<ExecutionQueueItem> items, CancellationToken ct)
    {
        var candidates = items.Where(IsUnstartedTerminal)
            .Select(item => (Item: item, References: ReadLegacySynchronizationReferences(item)))
            .Where(row => row.References is not null
                || AccessRemediationExecutionPolicy.HasConfirmedNoExternalEffects(row.Item.ResultJson)).ToArray();
        var result = new Dictionary<long, bool>();
        if (candidates.Length == 0) return result;
        var candidateIds = candidates.Select(row => row.Item.EntityId!.Value).Distinct().ToArray();
        var tasks = await AccessRemediationDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .Where(task => candidateIds.Contains(task.Id)).ToDictionaryAsync(task => task.Id, ct);
        var eligible = candidates.Where(row => tasks.TryGetValue(row.Item.EntityId!.Value, out var task)
            && !task.IsDeleted && !task.IsDryRunOnly
            && task.Status is (AccessRemediationStatuses.Failed or AccessRemediationStatuses.Cancelled)
            && (task.TechnicalRoleId.HasValue || task.TechnicalPermissionId.HasValue)
            && !task.ExecutedAt.HasValue && !task.VerifiedAt.HasValue).ToArray();
        if (eligible.Length == 0) return result;
        var ids = eligible.Select(row => row.Item.EntityId!.Value).Distinct().ToArray();
        var executions = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .Where(item => item.EntityType == nameof(AccessRemediationTask) && item.EntityId.HasValue && ids.Contains(item.EntityId.Value)
                && (item.JobType == ExecutionQueueTypes.AccessRemediationExecution || item.JobType == ExecutionQueueTypes.GrantPermission
                    || item.JobType == ExecutionQueueTypes.RevokePermission))
            .Select(item => new { TaskId = item.EntityId!.Value, item.Id, item.Attempts, item.ResultJson }).ToArrayAsync(ct);
        var runs = await db.AutomatedRemediationRuns.AsNoTracking().IgnoreQueryFilters()
            .Where(run => ids.Contains(run.AccessRemediationTaskId)).Select(run => new { run.AccessRemediationTaskId, run.ResultJson }).ToArrayAsync(ct);
        var written = await db.PlatformAccessChangeEvidence.AsNoTracking().IgnoreQueryFilters()
            .Where(row => row.AccessRemediationTaskId.HasValue && ids.Contains(row.AccessRemediationTaskId.Value)
                && row.Operation != TechnicalPermissionOperationTypes.Query)
            .Select(row => row.AccessRemediationTaskId!.Value).Distinct().ToArrayAsync(ct);
        var executionsByTask = executions.ToLookup(row => row.TaskId);
        var runsByTask = runs.ToLookup(run => run.AccessRemediationTaskId);
        var writtenTasks = written.ToHashSet();
        var legacy = new List<(ExecutionQueueItem Item, Guid[] References)>();
        foreach (var (item, references) in eligible)
        {
            var taskId = item.EntityId!.Value;
            // Una comprobación negativa no equivale a no haber comprobado el historial.
            result[item.Id] = false;
            if (writtenTasks.Contains(taskId)
                || AccessRemediationExecutionPolicy.HasPossibleExternalMutation(0, tasks[taskId].ResultSummary)
                || runsByTask[taskId].Any(run => AccessRemediationExecutionPolicy.HasPossibleExternalMutation(1, run.ResultJson))
                || executionsByTask[taskId].Any(row => row.Id != item.Id
                    && AccessRemediationExecutionPolicy.HasPossibleExternalMutation(row.Attempts, row.ResultJson))) continue;
            if (references is null) result[item.Id] = true;
            else legacy.Add((item, references));
        }

        if (legacy.Count == 0) return result;
        var dependencies = await AccessSynchronizationDependencyQuery.ForTasksAsync(db,
            legacy.Select(row => row.Item.EntityId!.Value).Distinct().ToArray(), ct,
            recordedConsultationIds: legacy.SelectMany(row => row.References).Distinct().ToArray(),
            explicitOriginCandidates: legacy.Where(row => row.Item.ParentExecutionQueueItemId.HasValue)
                .Select(row => row.Item.ParentExecutionQueueItemId!.Value).Distinct().ToArray());
        foreach (var (item, references) in legacy)
        {
            var consultations = AccessSynchronizationDependencyQuery.ForExecution(
                dependencies.GetValueOrDefault(item.EntityId!.Value) ?? [], item.ParentExecutionQueueItemId);
            result[item.Id] = references.All(id => consultations.Any(consultation => consultation.TaskId == id));
        }
        return result;
    }

    private static bool IsUnstartedTerminal(ExecutionQueueItem item)
        => item.JobType is (ExecutionQueueTypes.AccessRemediationExecution or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission)
            && item.EntityType == nameof(AccessRemediationTask) && item.EntityId.HasValue
            && item.Status is (ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled)
            && item.Attempts == 0 && !item.StartedAt.HasValue
            && AccessRemediationExecutionPolicy.IsKnownBeforeExternalMutation(item.ResultJson);

    private static Guid[]? ReadLegacySynchronizationReferences(ExecutionQueueItem item)
    {
        if (item.JobType != ExecutionQueueTypes.AccessRemediationExecution) return null;
        try
        {
            using var document = JsonDocument.Parse(item.ResultJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("retryEvidence", out _)
                || !root.TryGetProperty("failureCode", out var code) || code.ValueKind != JsonValueKind.String
                || code.GetString() != AccessRemediationFailureCodes.ObservationFailed
                || !root.TryGetProperty("phase", out var phase) || phase.ValueKind != JsonValueKind.String || phase.GetString() != "AntesDePlataforma"
                || !root.TryGetProperty("externalMutationStarted", out var mutation) || mutation.ValueKind != JsonValueKind.False
                || !root.TryGetProperty("synchronizationTaskIds", out var ids) || ids.ValueKind != JsonValueKind.Array
                || ids.GetArrayLength() == 0) return null;

            var references = new Guid[ids.GetArrayLength()];
            var index = 0;
            foreach (var id in ids.EnumerateArray())
            {
                if (id.ValueKind != JsonValueKind.String || !Guid.TryParse(id.GetString(), out var reference)
                    || reference == Guid.Empty) return null;
                references[index++] = reference;
            }
            return references;
        }
        catch (JsonException) { return null; }
    }
}
