using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Agile;

public sealed record SavePersonAgileRoleAssignmentRequest(
    Guid PersonId,
    string StructureType,
    Guid StructureId,
    Guid AgileRoleId,
    string? AssignmentMode,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? ValidFrom,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? ValidTo,
    string? Reason,
    IReadOnlyList<LogicalAccountRequirementDecision>? LogicalAccountDecisions = null,
    AccessExclusionSelection? Exclusions = null
)
{
    [JsonIgnore] public long InternalPersonId { get; init; }
    [JsonIgnore] public long InternalStructureId { get; init; }
    [JsonIgnore] public long InternalAgileRoleId { get; init; }
}
