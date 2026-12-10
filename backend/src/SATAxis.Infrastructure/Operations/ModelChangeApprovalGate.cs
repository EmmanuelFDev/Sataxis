using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class ModelChangeApprovalGate
{
    internal const string RequestSource = "ModelChangeRequest";

    internal static Task<bool> IsSatisfiedAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
        => IsSatisfiedAsync(db, "Model", task.PublicId, task.PayloadJson, ct);

    internal static Task<bool> IsSatisfiedAsync(SataxisDbContext db, ModelChangeRequest request, CancellationToken ct)
        => IsSatisfiedAsync(db, RequestSource, request.PublicId, request.PayloadJson, ct);

    private static async Task<bool> IsSatisfiedAsync(SataxisDbContext db, string sourceType, Guid publicId,
        string payloadJson, CancellationToken ct)
    {
        var flows = await db.ApprovalWorkflows.AsNoTracking()
            .Where(x => x.SourceType == sourceType && x.SourceId == publicId && x.IsCurrent).ToListAsync(ct);
        if (!IsSatisfied(payloadJson, flows)) return false;
        var contextual = flows.Where(flow => flow.Resolution is not null).ToArray();
        if (contextual.Length == 0) return true;
        var ids = contextual.Select(flow => flow.Id).ToArray();
        var approved = (await db.ApprovalWorkflowDecisions.AsNoTracking()
            .Where(vote => ids.Contains(vote.ApprovalWorkflowId) && vote.ObligationId != null && vote.Decision == "Approved")
            .Select(vote => new { vote.ApprovalWorkflowId, vote.Level, vote.ObligationId }).ToListAsync(ct))
            .ToLookup(vote => vote.ApprovalWorkflowId, vote => (vote.Level, vote.ObligationId!.Value));
        return contextual.All(flow => flow.Resolution!.HasAllRequiredVotes(approved[flow.Id]));
    }

    internal static bool IsSatisfied(ExecutionQueueItem task, IReadOnlyList<ApprovalWorkflow> flows)
        => IsSatisfied(task.PayloadJson, flows);

    private static bool IsSatisfied(string payloadJson, IReadOnlyList<ApprovalWorkflow> flows)
    {
        try
        {
            if (flows.Any(flow => flow.Resolution?.BlockReason is not null)) return false;
            using var payload = JsonDocument.Parse(payloadJson);
            var requirements = ModelChangeApprovalRequirements.Read(payload.RootElement);
            var required = 0;
            if (payload.RootElement.TryGetProperty("requiredApprovalCount", out var count)
                && (!count.TryGetInt32(out required) || required < 0)) return false;
            if (requirements.Count > 0 && required != requirements.Sum(x => x.RequiredApprovalCount)) return false;
            // Una solicitud con flujos persistidos no puede eludirlos reduciendo su contador a cero.
            if (required == 0) return flows.Count == 0;
            var hash = AccessChangeTaskApprovalState.ComputePayloadHash(payloadJson);
            if (requirements.Count == 0)
                return flows.Any(flow => flow.OperationType == string.Empty && flow.Status == "Approved"
                    && flow.ProposalHash == hash && flow.Levels.Count == required);
            return requirements.All(requirement => requirement.RequiredApprovalCount == 0 || flows.Any(flow =>
                flow.OperationType == requirement.FlowKey && flow.Status == "Approved" && flow.ProposalHash == hash
                && flow.Levels.Count == requirement.RequiredApprovalCount));
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            // Una propuesta ilegible nunca equivale a cero requisitos de aprobación.
            return false;
        }
    }

    internal static async Task RequireAsync(SataxisDbContext db, long taskId, CancellationToken ct, bool alreadyApplied = false)
    {
        var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
            .SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
        if (!await IsSatisfiedAsync(db, task, ct))
            throw new InvalidOperationException("El cambio completo requiere que todos sus flujos estén aprobados antes de aplicar el modelo.");
        if (!alreadyApplied)
            await ResourcePermissionApprovalGuard.RequireExecutionWithoutApprovalAsync(db, task.PayloadJson, task.RequestedBySysUserId, ct);
    }
}
