using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class AccessChangeTaskApplicationService
{
    private async Task<IReadOnlyList<ModelChangeApprovalRequirement>> FreezeApprovalRequirementsAsync(
        string entityType, string operationType, JsonObject payload, CancellationToken ct)
    {
        var operations = payload["operationTypes"]?.Deserialize<string[]>() ?? [operationType];
        if (operations.Length == 0 || !operations.Contains(operationType) || operations.Distinct(StringComparer.Ordinal).Count() != operations.Length)
            throw new InvalidOperationException("La propuesta no conserva un conjunto válido de operaciones.");
        payload["operationTypes"] = JsonSerializer.SerializeToNode(operations);
        payload["governanceEntityType"] = entityType;
        var scoped = payload["policyScopes"]?.Deserialize<ModelChangePolicyScope[]>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (scoped is not null && (scoped.Length == 0 || scoped.Any(x => x is null || ModelActionExecutionPolicies.Find(x.EntityType, x.OperationType) is null)
            || scoped.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count() != scoped.Length
            || !operations.ToHashSet(StringComparer.Ordinal).SetEquals(scoped.Select(x => x.OperationType))))
            throw new InvalidOperationException("Los ámbitos del cambio no coinciden con sus operaciones.");
        var scopes = ModelBusinessActionScopes.Resolve(scoped ?? operations.Select(operation => new ModelChangePolicyScope(entityType, operation)).ToArray(),
            JsonSerializer.SerializeToElement(payload));
        payload["businessPolicyScopes"] = JsonSerializer.SerializeToNode(scopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var requirements = new List<ModelChangeApprovalRequirement>();
        foreach (var scope in scopes)
        {
            var policy = await ActionGovernancePolicyResolver.ResolveAsync(_db, scope.EntityType, scope.OperationType, ct);
            var levels = policy.ApprovalLevels?.ToList() ?? [];
            await ApprovalWorkflowService.ValidateLevelsAsync(_db, levels, policy.RequiredApprovalCount, ct, previous: levels.ToArray());
            var definition = new ModelChangeApprovalRequirement(scope.OperationType, policy.PolicyId, policy.PolicyName,
                policy.PolicyRowVersion, policy.ExecutionMode, policy.RequiredApprovalCount, policy.AllowRequesterSelfApproval, levels, scope.EntityType);
            requirements.Add(definition);
        }
        payload["approvalRequirements"] = JsonSerializer.SerializeToNode(requirements, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return requirements;
    }

    private Task<IReadOnlyList<ModelChangeApprovalRequirementDto>> ApprovalRequirementsDtoAsync(
        ExecutionQueueItem item, long userId, CancellationToken ct)
        => ApprovalRequirementsDtoAsync("Model", item.PublicId, item.JobType, item.EntityType, item.OperationType,
            item.PayloadJson, item.Status == ExecutionQueueStatuses.Paused, userId, ct, item);

    private async Task<IReadOnlyList<ModelChangeApprovalRequirementDto>> ApprovalRequirementsDtoAsync(
        string source, Guid id, string jobType, string entityType, string operationType, string payload,
        bool pending, long userId, CancellationToken ct, ExecutionQueueItem? item = null)
    {
        IReadOnlyList<ModelChangeApprovalRequirement> requirements;
        try { requirements = ModelChangeApprovalRequirements.Read(payload); }
        catch (Exception error) when (error is System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException)
        {
            const string issue = "La propuesta conserva datos de aprobación inválidos. No se puede autorizar su aplicación.";
            return [new(operationType, AccessTaskOperationLabels.Model(jobType, operationType, entityType, entityType),
                null, "", null, "Unavailable", 0, 0, null, false, false)
                { ResolutionBlocked = true, ResolutionIssue = issue, DecisionBlockReason = issue }];
        }
        var workflows = await _db.ApprovalWorkflows.Where(x => x.SourceType == source && x.SourceId == id && x.IsCurrent).ToListAsync(ct);
        var result = new List<ModelChangeApprovalRequirementDto>();
        if (requirements.Count == 0)
        {
            foreach (var workflow in workflows)
            {
                var flow = await ApprovalFlowQuery.ReadAsync(_db, workflow, userId, ct, item);
                result.Add(new(operationType, flow.OperationLabel, null, flow.PolicyName, flow.WorkflowId, flow.Status,
                    flow.RequiredApprovalCount, flow.ApprovalCount, flow.CurrentLevel, flow.CanApprove, flow.CanReject)
                { CurrentUserDecision = flow.CurrentUserDecision, DecisionBlockReason = flow.DecisionBlockReason,
                    Steps = flow.Steps, EligibleObligationIds = flow.EligibleObligationIds, ResolutionBlocked = flow.ResolutionBlocked,
                    ConfiguredLevelCount = flow.ConfiguredLevelCount, RequiredDecisionCount = flow.RequiredDecisionCount,
                    ResolutionIssue = flow.ResolutionIssue, ResolutionDiagnostic = flow.ResolutionDiagnostic });
            }
            return result;
        }
        foreach (var requirement in requirements)
        {
            var flow = workflows.SingleOrDefault(x => x.OperationType == requirement.FlowKey);
            var workflowService = new ApprovalWorkflowService(_db);
            var decision = flow is null ? new ApprovalDecisionStateDto(false,
                requirement.RequiredApprovalCount == 0 ? "Esta operación no requiere aprobación." : "El flujo de aprobación no está disponible.")
                : await workflowService.DecisionStateAsync(flow, userId, ct);
            var canDecide = pending && decision.CanDecide;
            var policyEntity = ReadPayloadJson(payload, "governanceEntityType");
            var steps = flow is null ? [] : await ApprovalStepsQuery.ReadAsync(_db, flow, ct);
            var issue = flow is null ? null : flow.Resolution?.BlockReason ?? await workflowService.ReadLegacyLevelBlockAsync(flow, ct);
            result.Add(new(requirement.OperationType, AccessTaskOperationLabels.Model(jobType, requirement.OperationType,
                    requirement.EntityType ?? (string.IsNullOrWhiteSpace(policyEntity) ? entityType : policyEntity), entityType),
                requirement.PolicyId, requirement.PolicyName, flow?.PublicId,
                requirement.RequiredApprovalCount == 0 ? "NotRequired" : flow?.Status ?? "Unavailable",
                flow?.Resolution?.RequiredDecisions ?? requirement.RequiredApprovalCount, steps.Count(step => step.Status == "Approved"),
                flow?.CurrentLevel, canDecide, canDecide) { EntityType = requirement.EntityType, ScopeKey = requirement.FlowKey,
                    CurrentUserDecision = decision.CurrentUserDecision, DecisionBlockReason = decision.BlockReason,
                    Steps = steps, EligibleObligationIds = decision.ObligationIds, ResolutionBlocked = issue is not null,
                    ConfiguredLevelCount = requirement.RequiredApprovalCount,
                    RequiredDecisionCount = requirement.RequiredApprovalCount == 0 ? 0 : flow?.Resolution is { } resolution
                        ? resolution.RequiredDecisions : flow?.Levels.Count,
                    ResolutionIssue = issue, ResolutionDiagnostic = flow?.Resolution?.Diagnostic });
        }
        return result;
    }
}
