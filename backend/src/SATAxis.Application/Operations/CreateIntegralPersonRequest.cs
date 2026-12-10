using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public sealed record CreateIntegralPersonRequest(
    SavePersonRequest Person,
    IReadOnlyList<CreateIntegralPersonOrganizationalAssignmentRequest>? OrganizationalAssignments,
    IReadOnlyList<Guid>? LaborRoleIds,
    IReadOnlyList<CreateIntegralPersonAgileRoleAssignmentRequest>? AgileRoleAssignments,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OperationReason = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<LogicalAccountRequirementDecision>? LogicalAccountDecisions = null
);
