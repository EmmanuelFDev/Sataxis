using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public sealed record MovePersonOrganizationalAssignmentRequest(
    Guid OrganizationUnitPositionId,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? EffectiveAt,
    bool IsTemporary = false,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? ReturnAt = null,
    string? RowVersion = null,
    string? Reason = null,
    IReadOnlyList<LogicalAccountRequirementDecision>? LogicalAccountDecisions = null,
    bool UseCurrentTime = false,
    AccessExclusionSelection? Exclusions = null
);
