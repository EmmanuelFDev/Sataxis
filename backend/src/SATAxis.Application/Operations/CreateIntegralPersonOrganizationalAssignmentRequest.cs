using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public sealed record CreateIntegralPersonOrganizationalAssignmentRequest(
    Guid OrganizationUnitPositionId,
    bool IsPrimary,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset ValidFrom,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? ValidTo,
    AccessExclusionSelection? Exclusions = null
);
