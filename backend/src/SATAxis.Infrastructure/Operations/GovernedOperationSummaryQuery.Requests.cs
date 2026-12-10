using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

public static partial class GovernedOperationSummaryQuery
{
    private sealed record HistoryRow(long RootId, long EntityId, GovernedOperationSummaryDto Summary);

    private static async Task VisitRequestWindowsAsync(SataxisDbContext db, string entityType,
        IReadOnlyDictionary<long, Guid> entities, bool history, Func<IReadOnlyList<HistoryRow>, CancellationToken, Task> consume,
        CancellationToken ct, long[]? complete = null, Guid? source = null)
    {
        var ids = entities.Keys.ToArray();
        var query = db.ModelChangeRequests.AsNoTracking()
            .Where(x => x.EntityType == entityType && ids.Contains(x.EntityId));
        if (!history)
            query = query.Where(x => x.Status != ModelChangeRequestStatuses.Applied
                && x.Status != ModelChangeRequestStatuses.Rejected && x.Status != ModelChangeRequestStatuses.Withdrawn);
        if (complete is not null)
            query = query.Where(x => complete.Contains(x.EntityId) || x.PublicId == source);
        var cursor = 0L;
        while (true)
        {
            var window = await query.Where(x => x.Id > cursor).OrderBy(x => x.Id).Take(64).ToListAsync(ct);
            if (window.Count == 0) return;
            cursor = window[^1].Id;
            var joint = window.Where(x => GovernedOperationApprovalSummaryFactory.ReadRequirements(x.PayloadJson).Count > 1)
                .Select(x => x.PublicId).ToArray();
            var workflows = joint.Length == 0 ? [] : await db.ApprovalWorkflows.AsNoTracking()
                .Where(x => x.SourceType == ModelChangeApprovalGate.RequestSource && joint.Contains(x.SourceId) && x.IsCurrent)
                .Select(x => new ApprovalWorkflow { SourceType = x.SourceType, SourceId = x.SourceId, OperationType = x.OperationType,
                    Status = x.Status, CurrentLevel = x.CurrentLevel, IsCurrent = x.IsCurrent, ProposalHash = x.ProposalHash, Levels = x.Levels })
                .ToArrayAsync(ct);
            var flows = workflows.ToLookup(x => x.SourceId);
            // Sólo la tabla temporal mezcla las dos secuencias. Los vínculos siempre usan el ID público de negocio.
            var rows = window.Select(x => new HistoryRow(-x.Id, x.EntityId,
                RequestSummary(x, entities[x.EntityId], flows[x.PublicId].ToArray()))).ToArray();
            await consume(rows, ct);
            if (window.Count < 64) return;
        }
    }

    private static GovernedOperationSummaryDto RequestSummary(ModelChangeRequest request, Guid resource,
        IReadOnlyCollection<ApprovalWorkflow> workflows)
    {
        using var json = JsonDocument.Parse(request.PayloadJson);
        var kind = json.RootElement.GetProperty("jobType").GetString()!;
        var label = AccessTaskOperationLabels.CompoundActionFromPayload(kind, request.OperationType, request.EntityType, request.PayloadJson);
        var (status, state, description) = request.Status switch
        {
            ModelChangeRequestStatuses.PendingApproval => ("Paused", "PendingApproval", "Pendiente de aprobación"),
            ModelChangeRequestStatuses.PendingReason => ("Paused", "PendingReason", "Pendiente de Motivo"),
            ModelChangeRequestStatuses.Accepted => ("Accepted", "PendingExecution", "Pendiente de aplicación"),
            ModelChangeRequestStatuses.Scheduled => ("Scheduled", "Scheduled", "Programada"),
            ModelChangeRequestStatuses.Applied => ("Completed", "Applied", "Aplicada"),
            ModelChangeRequestStatuses.Withdrawn => ("Cancelled", "Cancelled", "Retirada"),
            ModelChangeRequestStatuses.Rejected => ("Rejected", "Rejected", "Rechazada"),
            ModelChangeRequestStatuses.Failed => ("Failed", "RequiresAttention", "Falló la aplicación"),
            _ => throw new InvalidOperationException("Estado de solicitud de cambio desconocido.")
        };
        var applied = request.Status == ModelChangeRequestStatuses.Applied;
        var terminal = applied || request.Status is ModelChangeRequestStatuses.Rejected or ModelChangeRequestStatuses.Withdrawn;
        var failed = request.Status == ModelChangeRequestStatuses.Failed;
        return new(request.PublicId, request.EntityType, resource, request.OperationType, "ModelChangeRequest",
            status, state, $"{label} · {description}", null, null, "", request.CreatedAt, request.ScheduledAt ?? request.CreatedAt,
            null, request.AppliedAt, !terminal && !failed, terminal, applied, applied ? "Applied" : terminal || failed ? "Unchanged" : "Pending",
            failed ? description : "", null, new(0, 0, 0, 0, 0))
        {
            ActionLabel = label,
            AllowsProfileEdit = request.ExecutionQueueItemId is null && request.ScheduledAt is null
                && request.Status is ModelChangeRequestStatuses.PendingApproval or ModelChangeRequestStatuses.Accepted
                && ModelFieldDelta.AllowsProfileEdit(json.RootElement),
            OperationLabel = AccessTaskOperationLabels.ModelFromPayload(kind, request.OperationType, request.EntityType, request.PayloadJson),
            OperationApprovals = GovernedOperationApprovalSummaryFactory.Create(ModelChangeApprovalGate.RequestSource,
                request.PublicId, request.EntityType, kind, request.PayloadJson,
                GovernedOperationApprovalSummaryFactory.ReadRequirements(request.PayloadJson), workflows)
        };
    }
}
