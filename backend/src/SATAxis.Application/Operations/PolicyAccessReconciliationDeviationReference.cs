using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public sealed record PolicyAccessReconciliationDeviationReference(
    Guid DeviationId,
    string DeviationNumber,
    string DeviationType,
    string Status)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LogicalAccountRequirementEvidence? LogicalAccountRequirement { get; init; }
}

public sealed record LogicalAccountRequirementEvidence(
    Guid OriginTaskId,
    Guid ApplicationId,
    Guid ConnectorId,
    DateTimeOffset EvaluatedAt,
    LogicalAccountRequirementStatus Status,
    IReadOnlyList<Guid> GrantRoleIds,
    IReadOnlyList<Guid> GrantPermissionIds);
