using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class GovernedOperationApprovalSummaryQuery
{
    internal static async Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationApprovalSummaryDto>>> LoadAsync(
        SataxisDbContext db, IReadOnlyCollection<ExecutionQueueItem> tasks, CancellationToken ct)
    {
        var requirements = tasks.ToDictionary(task => task.Id,
            task => GovernedOperationApprovalSummaryFactory.ReadRequirements(task.PayloadJson));
        var joint = tasks.Where(task => requirements[task.Id].Count > 1).ToArray();
        if (joint.Length == 0) return new Dictionary<long, IReadOnlyList<GovernedOperationApprovalSummaryDto>>();
        var ids = joint.Select(task => task.PublicId).ToArray();
        // Una lectura por lote; no recuperar actores, evidencia completa ni capacidades para un tooltip.
        var workflows = await db.ApprovalWorkflows.IgnoreQueryFilters().AsNoTracking()
            .Where(flow => flow.SourceType == "Model" && ids.Contains(flow.SourceId) && flow.IsCurrent && !flow.IsDeleted)
            .Select(flow => new ApprovalWorkflow { SourceType = flow.SourceType, SourceId = flow.SourceId,
                OperationType = flow.OperationType, Status = flow.Status, CurrentLevel = flow.CurrentLevel,
                IsCurrent = flow.IsCurrent, ProposalHash = flow.ProposalHash, Levels = flow.Levels }).ToArrayAsync(ct);
        var bySource = workflows.ToLookup(flow => flow.SourceId);
        return joint.ToDictionary(task => task.Id, task => GovernedOperationApprovalSummaryFactory.Create(
            task, requirements[task.Id], bySource[task.PublicId].ToArray()));
    }
}
