using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public static class GovernedOperationApprovalSummaryFactory
{
    public static IReadOnlyList<ModelChangeApprovalRequirement> ReadRequirements(string payloadJson)
    {
        try
        {
            using var json = JsonDocument.Parse(payloadJson);
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("approvalRequirements", out _)) return [];
            return ModelChangeApprovalRequirements.Read(json.RootElement);
        }
        // La historia sin contrato válido conserva su presentación, sin inventar aprobaciones.
        catch (JsonException) { return []; }
        catch (InvalidOperationException) { return []; }
    }

    public static IReadOnlyList<GovernedOperationApprovalSummaryDto> Create(ExecutionQueueItem task,
        IReadOnlyList<ModelChangeApprovalRequirement> requirements, IReadOnlyCollection<ApprovalWorkflow> workflows)
        => Create("Model", task.PublicId, task.EntityType, task.JobType, task.PayloadJson, requirements, workflows);

    public static IReadOnlyList<GovernedOperationApprovalSummaryDto> Create(string sourceType, Guid sourceId,
        string entityType, string jobType, string payloadJson, IReadOnlyList<ModelChangeApprovalRequirement> requirements,
        IReadOnlyCollection<ApprovalWorkflow> workflows)
    {
        if (requirements.Count < 2) return [];
        var hash = AccessChangeTaskApprovalState.ComputePayloadHash(payloadJson);
        var current = workflows.Where(flow => flow.SourceType == sourceType && flow.SourceId == sourceId
            && flow.IsCurrent && !flow.IsDeleted).ToLookup(flow => flow.OperationType);
        var multipleEntities = requirements.Select(item => item.EntityType ?? entityType).Distinct().Count() > 1;
        return requirements.Select(requirement =>
        {
            var entity = requirement.EntityType ?? entityType;
            var candidates = current[requirement.FlowKey].Where(flow => flow.ProposalHash == hash
                && flow.Levels.Count == requirement.RequiredApprovalCount).ToArray();
            var flow = candidates.Length == 1 ? candidates[0] : null;
            var status = requirement.RequiredApprovalCount == 0 ? "NotRequired" : flow?.Status ?? "Unavailable";
            var count = flow?.Status == "Approved" ? requirement.RequiredApprovalCount
                : Math.Clamp((flow?.CurrentLevel ?? 1) - 1, 0, requirement.RequiredApprovalCount);
            var label = multipleEntities ? AccessTaskOperationLabels.Model(jobType, requirement.OperationType, entity, entityType)
                : AccessTaskOperationLabels.Action(jobType, requirement.OperationType, entity);
            return new GovernedOperationApprovalSummaryDto(entity, requirement.OperationType, label, status, requirement.RequiredApprovalCount, count);
        }).ToArray();
    }
}
