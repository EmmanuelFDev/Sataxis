using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public sealed record CreatePersonOrganizationalAssignmentRequest(
    Guid PersonId,
    Guid OrganizationUnitPositionId,
    bool IsPrimary,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset ValidFrom,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? ValidTo,
    string? OperationReason = null,
    IReadOnlyList<LogicalAccountRequirementDecision>? LogicalAccountDecisions = null,
    AccessExclusionSelection? Exclusions = null
);
