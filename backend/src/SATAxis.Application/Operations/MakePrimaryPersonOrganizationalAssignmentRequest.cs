using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public sealed record MakePrimaryPersonOrganizationalAssignmentRequest(
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset EffectiveAt,
    string? Reason = null
);
