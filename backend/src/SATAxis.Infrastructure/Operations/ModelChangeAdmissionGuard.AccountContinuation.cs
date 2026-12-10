using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static partial class ModelChangeAdmissionGuard
{
    private static async Task<HashSet<long>> ResolvedAccountPlansAsync(SataxisDbContext db, Proposal edit,
        IEnumerable<ExecutionQueueItem> candidates, IEnumerable<ExecutionQueueItem> known, CancellationToken ct)
    {
        if (edit.EntityType is not (nameof(BusinessApplication) or nameof(Connector) or nameof(TechnicalConnection))
            || edit.OperationType != ExecutionOperationTypes.UpdateAttributes
            || edit.UpdateIntent?.ChangedProperties is not ["description"]) return [];
        var roots = candidates.Where(x => x.Status == ExecutionQueueStatuses.Completed && x.EntityType == nameof(Person)
            && x.JobType == ExecutionQueueTypes.AccessModelReconciliation
            && ApplicationConnectorAccountRecipientAccessService.IsAccountCreationPlan(x.PayloadJson)).ToArray();
        if (roots.Length == 0) return [];
        var children = known.ToLookup(x => x.ParentExecutionQueueItemId);
        var allowed = new HashSet<long>();
        foreach (var root in roots)
        {
            var live = children[root.Id].ToArray();
            if (live.Length == 0 || live.Any(x => x.JobType != ExecutionQueueTypes.AccessRemediationExecution
                || x.EntityType != nameof(AccessRemediationTask) || !MatchesRemediationTarget(x)
                || x.Status != ExecutionQueueStatuses.Failed || children.Contains(x.Id))) continue;
            var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleOrDefaultAsync(x =>
                x.ExecutionQueueItemId == root.Id && x.EntityType == root.EntityType && x.EntityId == root.EntityId
                && x.AppliedAt != null && x.RevertedAt == null && !x.IsDeleted, ct);
            if (snapshot is null || snapshot.EffectiveSnapshotHash != ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(snapshot.AfterJson))
                continue;
            var taskIds = live.Select(x => x.EntityId!.Value).Distinct().ToArray();
            var targets = await (from task in db.AccessRemediationTasks.AsNoTracking()
                join recipient in db.ApplicationConnectorAccountRecipients on task.ApplicationConnectorAccountRecipientId equals recipient.Id
                join binding in db.AccountTechnicalConnections on task.AccountTechnicalConnectionId equals binding.Id
                join link in db.BusinessApplicationConnectors on recipient.BusinessApplicationConnectorId equals link.Id
                where taskIds.Contains(task.Id) && task.PersonId == root.EntityId && task.PersonId == recipient.PersonId
                    && task.RemediationType == "GovernedAccountResolveOrLink" && task.Status == AccessRemediationStatuses.Failed
                    && binding.AccountId == task.AccountId && binding.ConnectorId == task.ConnectorId
                    && recipient.AccountTechnicalConnectionId == binding.Id && link.ConnectorId == binding.ConnectorId
                    && link.BusinessApplicationId == task.BusinessApplicationId
                    && db.Accounts.Any(a => a.Id == binding.AccountId && a.PersonId == task.PersonId)
                    && db.AccessRemediationTaskOrigins.Any(o => o.AccessRemediationTaskId == task.Id && o.ExecutionQueueItemId == root.Id)
                select new { task.Id, binding.ConnectorId }).ToArrayAsync(ct);
            if (targets.Length != taskIds.Length) continue;
            var origins = await db.AccessRemediationTaskOrigins.Where(o => taskIds.Contains(o.AccessRemediationTaskId))
                .Select(o => o.ExecutionQueueItemId).Distinct().ToArrayAsync(ct);
            if (await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, origins)
                .CountAsync(x => !x.IsDeleted && x.Status == ExecutionQueueStatuses.Completed, ct) != origins.Length) continue;
            var connectorIds = targets.Select(t => t.ConnectorId).Distinct().ToArray();
            if (await TechnicalTemplateDependency.UsesAsync(db, db.Connectors.Where(x => connectorIds.Contains(x.Id)),
                new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    { "applicationDescription", "connectorDescription", "connectionDescription", "description" }, ct)) continue;
            allowed.Add(root.Id);
        }
        return allowed;
    }

    // El Worker prioriza el destino del mensaje. En mensajes anteriores sin esa
    // propiedad usa EntityId. Un mensaje dañado no demuestra qué ficha va a usar.
    internal static bool MatchesRemediationTarget(ExecutionQueueItem child)
    {
        if (child.EntityId is not > 0) return false;
        if (string.IsNullOrWhiteSpace(child.PayloadJson)) return true;
        try
        {
            using var document = JsonDocument.Parse(child.PayloadJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return false;
            var found = false;
            foreach (var field in document.RootElement.EnumerateObject())
            {
                if (!field.NameEquals("accessRemediationTaskId")) continue;
                if (found || !long.TryParse(field.Value.ToString(), out var id) || id != child.EntityId) return false;
                found = true;
            }
            return true;
        }
        catch (JsonException) { return false; }
    }
}
