using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class ApprovalFlowQuery
{
    internal static async Task<ApprovalFlowDto> ReadAsync(SataxisDbContext db, ApprovalWorkflow workflow,
        long userId, CancellationToken ct, ExecutionQueueItem? model = null)
    {
        var service = new ApprovalWorkflowService(db);
        var state = await service.DecisionStateAsync(workflow, userId, ct);
        var policyName = string.Empty;
        var operationLabel = "Cambio de modelo";
        var historical = workflow.IsCurrent ? null : ApprovalReportSnapshotFactory.Read(workflow);
        if (historical?.Version != 1) historical = null;
        if (historical is not null)
        {
            policyName = historical.PolicyName;
            operationLabel = historical.FlowOperation;
        }
        else if (workflow.SourceType == "Model")
        {
            model ??= db.ExecutionQueueItems.Local.FirstOrDefault(x => x.PublicId == workflow.SourceId)
                ?? await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
                    .SingleOrDefaultAsync(x => x.PublicId == workflow.SourceId && !x.IsDeleted, ct);
            if (model is not null)
            {
                var requirement = ModelChangeApprovalRequirements.Read(model.PayloadJson)
                    .SingleOrDefault(x => x.FlowKey == workflow.OperationType);
                if (!string.IsNullOrWhiteSpace(requirement?.PolicyName)) policyName = requirement.PolicyName;
                else
                {
                    using var payload = JsonDocument.Parse(model.PayloadJson);
                    if (payload.RootElement.TryGetProperty("actionGovernancePolicyName", out var frozenName)
                        && frozenName.ValueKind == JsonValueKind.String)
                        policyName = frozenName.GetString() ?? string.Empty;
                    else if (payload.RootElement.TryGetProperty("actionGovernancePolicyId", out var frozenId)
                        && frozenId.ValueKind == JsonValueKind.String && frozenId.TryGetGuid(out var policyId))
                        policyName = await db.ActionGovernancePolicies.IgnoreQueryFilters().AsNoTracking()
                            .Where(x => x.PublicId == policyId).Select(x => x.Name).SingleOrDefaultAsync(ct) ?? string.Empty;
                }
                operationLabel = AccessTaskOperationLabels.Model(model.JobType, requirement?.OperationType ?? model.OperationType,
                    requirement?.EntityType ?? model.EntityType, model.EntityType);
            }
        }
        else if (workflow.SourceType == ModelChangeApprovalGate.RequestSource)
        {
            var request = await db.ModelChangeRequests.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == workflow.SourceId, ct);
            if (request is not null)
            {
                var rule = ModelChangeApprovalRequirements.Read(request.PayloadJson).SingleOrDefault(x => x.FlowKey == workflow.OperationType);
                policyName = rule?.PolicyName ?? "";
                operationLabel = AccessTaskOperationLabels.Model("ModelChangeRequest", rule?.OperationType ?? request.OperationType,
                    rule?.EntityType ?? request.EntityType, request.EntityType);
            }
        }
        else if (workflow.SourceType == "Access")
        {
            var task = await db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.PublicId == workflow.SourceId).Select(x => new { x.RemediationType, x.EffectiveGovernancePolicyName }).SingleOrDefaultAsync(ct);
            if (task is not null)
            {
                operationLabel = AccessTaskOperationLabels.Access(task.RemediationType);
                if (!string.IsNullOrWhiteSpace(task.EffectiveGovernancePolicyName)) policyName = task.EffectiveGovernancePolicyName;
            }
        }
        var steps = await ApprovalStepsQuery.ReadAsync(db, workflow, ct);
        var issue = workflow.Resolution?.BlockReason ?? await service.ReadLegacyLevelBlockAsync(workflow, ct);
        return new(workflow.PublicId, operationLabel, policyName, workflow.IsCurrent ? workflow.Status : "Superseded",
            workflow.Resolution?.RequiredDecisions ?? workflow.Levels.Count, steps.Count(step => step.Status == "Approved"),
            workflow.CurrentLevel, state.CanDecide, state.CanDecide, state.CurrentUserDecision, state.BlockReason)
        {
            Steps = steps, EligibleObligationIds = state.ObligationIds,
            ResolutionBlocked = issue is not null,
            ConfiguredLevelCount = workflow.Levels.Count,
            RequiredDecisionCount = workflow.Resolution is null ? workflow.Levels.Count : workflow.Resolution.RequiredDecisions,
            ResolutionIssue = issue,
            ResolutionDiagnostic = workflow.Resolution?.Diagnostic
        };
    }

    internal static async Task<IReadOnlyList<ApprovalCycleHistoryDto>> ReadPreviousCyclesAsync(SataxisDbContext db,
        string sourceType, Guid sourceId, CancellationToken ct, ExecutionQueueItem? model = null)
    {
        var previous = await db.ApprovalWorkflows.AsNoTracking()
            .Where(flow => flow.SourceType == sourceType && flow.SourceId == sourceId && !flow.IsCurrent)
            .OrderByDescending(flow => flow.CreatedAt).ThenBy(flow => flow.Id).ToArrayAsync(ct);
        var cycles = new List<ApprovalCycleHistoryDto>();
        foreach (var cycle in previous.GroupBy(flow => flow.ReportCycleId))
        {
            var flows = new List<ApprovalFlowDto>();
            foreach (var flow in cycle)
                flows.Add(await ReadAsync(db, flow, 0, ct, model));
            cycles.Add(new(cycle.Key, cycle.Min(flow => flow.CreatedAt), cycle.Max(flow => flow.ResolvedAt), flows));
        }
        return cycles;
    }
}
