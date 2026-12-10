using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public sealed record CreateIntegralPersonAgileRoleAssignmentRequest(
    string StructureType,
    Guid StructureId,
    Guid AgileRoleId,
    string? AssignmentMode,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? ValidFrom,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? ValidTo,
    string? Reason,
    AccessExclusionSelection? Exclusions = null
);
