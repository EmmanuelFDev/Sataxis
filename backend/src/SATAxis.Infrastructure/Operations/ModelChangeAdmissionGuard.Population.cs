using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static partial class ModelChangeAdmissionGuard
{
    // El snapshot y su población se confirman junto al modelo. La cola sólo
    // demuestra la procedencia. Una continuación desconocida conserva el contrato anterior.
    private static async Task<HashSet<long>> ConsumedPopulationReferencesAsync(SataxisDbContext db,
        IEnumerable<ExecutionQueueItem> candidates, IEnumerable<ExecutionQueueItem> known, CancellationToken ct)
    {
        var roots = candidates.Where(x => x.EntityType == nameof(OrganizationUnit)
            && HasReferenceVariant(x)).ToDictionary(x => x.Id);
        if (roots.Count == 0) return [];
        var ids = roots.Keys.ToArray();
        var snapshots = await db.AccessChangeEntitySnapshots.AsNoTracking()
            .Where(x => ids.Contains(x.ExecutionQueueItemId) && !x.IsDeleted && x.AppliedAt != null && x.RevertedAt == null)
            .ToListAsync(ct);
        var children = known.Where(x => x.ParentExecutionQueueItemId.HasValue)
            .ToLookup(x => x.ParentExecutionQueueItemId!.Value);
        var consumed = new HashSet<long>();
        foreach (var snapshot in snapshots)
        {
            var root = roots[snapshot.ExecutionQueueItemId];
            if (snapshot.EntityId != root.EntityId || snapshot.EntityType != root.EntityType) continue;
            var live = children[root.Id].ToArray();
            // Antes de registrar el primer hijo, la autoridad es el checkpoint aplicado.
            // Una rama desconocida o dos hijos para la misma Persona requieren revisión.
            if (live.Any(x => children.Contains(x.Id)) || live.DistinctBy(x => x.EntityId).Count() != live.Length) continue;
            try
            {
                var checkpoint = ModelPopulationReconciliationCheckpointService.RequireAppliedScope(root, snapshot);
                if (live.All(child => MatchesContinuation(child, checkpoint))) consumed.Add(root.Id);
            }
            catch (Exception error) when (error is InvalidOperationException or JsonException)
            {
                // Evidencia histórica ilegible: conservar el alcance original.
            }
        }
        return consumed;
    }

    internal static bool MatchesContinuation(ExecutionQueueItem child, PolicyAccessReconciliationCheckpoint checkpoint)
    {
        if (child.JobType != ExecutionQueueTypes.AccessModelPersonReconciliation
            || child.EntityType != nameof(Person) || child.EntityId is not > 0
            || !checkpoint.PopulationResolved || !checkpoint.PersonScopes.TryGetValue(child.EntityId.Value, out var scope)
            || (!scope.HasTechnicalTargets && !scope.ReconcileAccountSelection)
            || string.IsNullOrWhiteSpace(child.PayloadJson)) return false;
        var operation = JsonSerializer.Deserialize<AccessModelPersonReconciliationRequest>(child.PayloadJson, Json);
        return operation?.PersonId == child.EntityId && operation.ReconciliationScope is not null
            && JsonSerializer.Serialize(scope) == JsonSerializer.Serialize(operation.ReconciliationScope);
    }

    private static bool ConsumedRead(ModelChangeAdmissionScope prior, Proposal proposal)
        => !prior.Writes && proposal.OperationType == ExecutionOperationTypes.UpdateAttributes
            && proposal.UpdateIntent is { ChangedProperties.Count: > 0 } edit
            && prior.EntityType == proposal.EntityType && prior.EntityId == proposal.EntityId
            && prior.EntityType switch
            {
                nameof(Company) => edit.ChangedProperties.All(CompanyFields.Contains),
                nameof(OrganizationUnitType) or nameof(BusinessProcess) =>
                    edit.ChangedProperties.All(x => x is "name" or "description"),
                _ => false
            };

    private static readonly HashSet<string> CompanyFields = new(StringComparer.Ordinal)
        { "code", "name", "legalName", "taxId", "description" };
}
