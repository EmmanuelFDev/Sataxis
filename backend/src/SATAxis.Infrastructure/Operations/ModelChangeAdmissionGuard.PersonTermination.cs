using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static partial class ModelChangeAdmissionGuard
{
    private static async Task<HashSet<long>> ReadTerminalContinuationsAsync(SataxisDbContext db, Proposal proposal,
        IReadOnlyDictionary<long, ExecutionQueueItem> known, CancellationToken ct)
    {
        if (proposal.EntityType != nameof(Person) || proposal.OperationType is not (ExecutionOperationTypes.Delete or ExecutionOperationTypes.Deactivate)) return [];
        var references = PersonEmploymentTermination.ReadTerminalReferences(proposal.OperationVariant, proposal.ModelDefinitionJson,
            proposal.BeforeJson, proposal.AfterJson, proposal.EntityId);
        if (references is null) return [];
        var continuations = known.Values.Where(x => PersonEmploymentTermination.IsUnstartedContinuation(x, proposal.EntityId, references))
            .Select(x => x.Id).ToHashSet();
        if (continuations.Count == 0) return [];
        // La raíz ya aplicada sólo deja de ocupar el modelo si todos sus descendientes
        // pendientes son continuaciones propias que este cierre puede cancelar sin ejecutarlas.
        foreach (var ancestor in known.Values.Where(x => x.Status == ExecutionQueueStatuses.Completed))
        {
            var descendants = known.Values.Where(x => Pending.Contains(x.Status) && DescendsFrom(x, ancestor.Id, known)).ToArray();
            if (descendants.Length == 0 || descendants.Any(x => !continuations.Contains(x.Id))) continue;
            if (await db.AccessChangeEntitySnapshots.AsNoTracking().AnyAsync(x => !x.IsDeleted
                && x.ExecutionQueueItemId == ancestor.Id && x.AppliedAt.HasValue, ct)) continuations.Add(ancestor.Id);
        }
        return continuations;
    }

    private static bool DescendsFrom(ExecutionQueueItem child, long ancestorId, IReadOnlyDictionary<long, ExecutionQueueItem> known)
    {
        var parentId = child.ParentExecutionQueueItemId;
        var visited = new HashSet<long>();
        while (parentId is long id && visited.Add(id) && known.TryGetValue(id, out var parent))
        {
            if (id == ancestorId) return true;
            parentId = parent.ParentExecutionQueueItemId;
        }
        return false;
    }
}
